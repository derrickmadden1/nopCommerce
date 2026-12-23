using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Security;
using Nop.Core.Http;
using Nop.Core.Infrastructure;
using Nop.Data;
using Nop.Services.Customers;
using Nop.Services.Orders;
using Nop.Services.Reminders;
using Nop.Web.Controllers;
using NUnit.Framework;

namespace Nop.Tests.Nop.Services.Tests.Reminders;

[TestFixture]
public class GuestCartRecoveryTests : ServiceTest
{
    private readonly ICustomerService _customerService;
    private readonly IRepository<Customer> _customerRepository;
    private readonly IRepository<ShoppingCartItem> _shoppingCartRepository;
    private readonly IShoppingCartService _shoppingCartService;
    private readonly IStoreContext _storeContext;
    private readonly IWorkContext _workContext;
    private readonly SecuritySettings _securitySettings;

    private readonly List<Customer> _createdCustomers = new();
    private readonly List<ShoppingCartItem> _createdCartItems = new();
    private Customer _originalCurrentCustomer;

    public GuestCartRecoveryTests()
    {
        _customerService = GetService<ICustomerService>();
        _customerRepository = GetService<IRepository<Customer>>();
        _shoppingCartRepository = GetService<IRepository<ShoppingCartItem>>();
        _shoppingCartService = GetService<IShoppingCartService>();
        _storeContext = GetService<IStoreContext>();
        _workContext = GetService<IWorkContext>();
        _securitySettings = GetService<SecuritySettings>();
    }

    [SetUp]
    public async Task SetUp()
    {
        _originalCurrentCustomer = await _workContext.GetCurrentCustomerAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_originalCurrentCustomer is not null)
            await _workContext.SetCurrentCustomerAsync(_originalCurrentCustomer);
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        var dataProvider = GetService<INopDataProvider>();

        foreach (var item in _createdCartItems)
            await dataProvider.DeleteEntityAsync(item);

        var customerIds = _createdCustomers.Select(c => c.Id).ToList();
        if (customerIds.Any())
        {
            var remainingItems = _shoppingCartRepository.Table
                .Where(item => customerIds.Contains(item.CustomerId))
                .ToList();
            foreach (var item in remainingItems)
                await dataProvider.DeleteEntityAsync(item);
        }

        foreach (var customer in _createdCustomers)
        {
            var roles = await _customerService.GetCustomerRolesAsync(customer, showHidden: true);
            foreach (var role in roles)
                await _customerService.RemoveCustomerRoleMappingAsync(customer, role);

            await dataProvider.DeleteEntityAsync(customer);
        }
    }

    private async Task<Customer> CreateCustomerInRoleAsync(string roleSystemName)
    {
        var customer = new Customer
        {
            CustomerGuid = Guid.NewGuid(),
            Active = true,
            CreatedOnUtc = DateTime.UtcNow,
            LastActivityDateUtc = DateTime.UtcNow
        };
        await _customerRepository.InsertAsync(customer, false);
        _createdCustomers.Add(customer);

        var role = await _customerService.GetCustomerRoleBySystemNameAsync(roleSystemName);
        await _customerService.AddCustomerRoleMappingAsync(new CustomerCustomerRoleMapping
        {
            CustomerId = customer.Id,
            CustomerRoleId = role.Id
        });

        return customer;
    }

    [Test]
    public void TokenHelperShouldRoundTripValidToken()
    {
        var guid = Guid.NewGuid();
        var now = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        var token = GuestCartRecoveryTokenHelper.CreateToken(guid, "test-secret-key", TimeSpan.FromDays(14), now);

        token.Should().NotBeNullOrWhiteSpace();
        GuestCartRecoveryTokenHelper.TryValidateToken(token, "test-secret-key", out var parsedGuid, now.AddDays(13))
            .Should().BeTrue();
        parsedGuid.Should().Be(guid);
    }

    [Test]
    public void TokenHelperShouldRejectExpiredTamperedOrWrongKeyTokens()
    {
        var guid = Guid.NewGuid();
        var now = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        var token = GuestCartRecoveryTokenHelper.CreateToken(guid, "test-secret-key", TimeSpan.FromDays(7), now);

        GuestCartRecoveryTokenHelper.TryValidateToken(token, "test-secret-key", out _, now.AddDays(8))
            .Should().BeFalse();

        GuestCartRecoveryTokenHelper.TryValidateToken(token, "wrong-secret-key", out _, now.AddHours(1))
            .Should().BeFalse();

        var tampered = token[..^1] + (token[^1] == 'A' ? 'B' : 'A');
        GuestCartRecoveryTokenHelper.TryValidateToken(tampered, "test-secret-key", out _, now.AddHours(1))
            .Should().BeFalse();

        GuestCartRecoveryTokenHelper.TryValidateToken("not-a-valid-token", "test-secret-key", out _, now)
            .Should().BeFalse();
    }

    [Test]
    public async Task RecoverGuestCartShouldRestoreItemsAcrossDevicesIdempotentlyAndRedirectToCart()
    {
        var sourceGuest = await CreateCustomerInRoleAsync(NopCustomerDefaults.GuestsRoleName);
        var targetGuest = await CreateCustomerInRoleAsync(NopCustomerDefaults.GuestsRoleName);
        var store = await _storeContext.GetCurrentStoreAsync();

        var sourceItem = new ShoppingCartItem
        {
            StoreId = store.Id,
            ShoppingCartTypeId = (int)ShoppingCartType.ShoppingCart,
            CustomerId = sourceGuest.Id,
            ProductId = 4,
            Quantity = 2,
            CreatedOnUtc = DateTime.UtcNow.AddHours(-2),
            UpdatedOnUtc = DateTime.UtcNow.AddHours(-2)
        };
        await _shoppingCartRepository.InsertAsync(sourceItem, false);
        _createdCartItems.Add(sourceItem);

        await _workContext.SetCurrentCustomerAsync(targetGuest);

        var token = GuestCartRecoveryTokenHelper.CreateToken(sourceGuest.CustomerGuid, _securitySettings.EncryptionKey);
        var controller = (ShoppingCartController)EngineContext.Current.ResolveUnregistered(typeof(ShoppingCartController));

        var firstResult = await controller.RecoverGuestCart(token);
        firstResult.Should().BeOfType<RedirectToRouteResult>()
            .Which.RouteName.Should().Be(NopRouteNames.General.CART);

        var recoveredCart = await _shoppingCartService.GetShoppingCartAsync(targetGuest, ShoppingCartType.ShoppingCart, store.Id);
        recoveredCart.Should().HaveCount(1);
        recoveredCart[0].ProductId.Should().Be(4);
        recoveredCart[0].Quantity.Should().Be(2);

        // Clicking the recovery link a second time must not double quantities
        var secondResult = await controller.RecoverGuestCart(token);
        secondResult.Should().BeOfType<RedirectToRouteResult>()
            .Which.RouteName.Should().Be(NopRouteNames.General.CART);

        var cartAfterSecondClick = await _shoppingCartService.GetShoppingCartAsync(targetGuest, ShoppingCartType.ShoppingCart, store.Id);
        cartAfterSecondClick.Should().HaveCount(1);
        cartAfterSecondClick[0].Quantity.Should().Be(2);
    }

    [Test]
    public async Task RecoverGuestCartShouldIgnoreRegisteredCustomerTokenAndInvalidToken()
    {
        var registeredCustomer = await CreateCustomerInRoleAsync(NopCustomerDefaults.RegisteredRoleName);
        var targetGuest = await CreateCustomerInRoleAsync(NopCustomerDefaults.GuestsRoleName);
        var store = await _storeContext.GetCurrentStoreAsync();

        var registeredItem = new ShoppingCartItem
        {
            StoreId = store.Id,
            ShoppingCartTypeId = (int)ShoppingCartType.ShoppingCart,
            CustomerId = registeredCustomer.Id,
            ProductId = 4,
            Quantity = 1,
            CreatedOnUtc = DateTime.UtcNow.AddHours(-2),
            UpdatedOnUtc = DateTime.UtcNow.AddHours(-2)
        };
        await _shoppingCartRepository.InsertAsync(registeredItem, false);
        _createdCartItems.Add(registeredItem);

        await _workContext.SetCurrentCustomerAsync(targetGuest);

        var controller = (ShoppingCartController)EngineContext.Current.ResolveUnregistered(typeof(ShoppingCartController));

        var registeredToken = GuestCartRecoveryTokenHelper.CreateToken(registeredCustomer.CustomerGuid, _securitySettings.EncryptionKey);
        var result = await controller.RecoverGuestCart(registeredToken);
        result.Should().BeOfType<RedirectToRouteResult>()
            .Which.RouteName.Should().Be(NopRouteNames.General.CART);

        var invalidResult = await controller.RecoverGuestCart("tampered.token");
        invalidResult.Should().BeOfType<RedirectToRouteResult>()
            .Which.RouteName.Should().Be(NopRouteNames.General.CART);

        var targetCart = await _shoppingCartService.GetShoppingCartAsync(targetGuest, ShoppingCartType.ShoppingCart, store.Id);
        targetCart.Should().BeEmpty();
    }
}
