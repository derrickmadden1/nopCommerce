using AwesomeAssertions;
using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Reminders;
using Nop.Core.Domain.Shipping;
using Nop.Data;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Messages;
using Nop.Services.Reminders;
using NUnit.Framework;

namespace Nop.Tests.Nop.Services.Tests.Reminders;

[TestFixture]
public class ProcessAbandonedCartsTaskTests : ServiceTest
{
    private readonly IAddressService _addressService;
    private readonly ICustomerService _customerService;
    private readonly IMessageTemplateService _messageTemplateService;
    private readonly INewsLetterSubscriptionService _newsLetterSubscriptionService;
    private readonly IRepository<Address> _addressRepository;
    private readonly IRepository<Customer> _customerRepository;
    private readonly IRepository<CustomerAddressMapping> _customerAddressMappingRepository;
    private readonly IRepository<Order> _orderRepository;
    private readonly IRepository<QueuedEmail> _queuedEmailRepository;
    private readonly IRepository<ShoppingCartItem> _shoppingCartRepository;
    private readonly IStoreContext _storeContext;
    private readonly IWorkflowMessageService _workflowMessageService;
    private readonly ReminderSettings _reminderSettings;

    private readonly List<Customer> _createdCustomers = new();
    private readonly List<Address> _createdAddresses = new();
    private readonly List<ShoppingCartItem> _createdCartItems = new();
    private readonly List<QueuedEmail> _createdQueuedEmails = new();
    private readonly List<NewsLetterSubscription> _createdSubscriptions = new();
    private readonly List<Order> _createdOrders = new();

    private bool _originalAbandonedCartEnabled;
    private DateTime? _originalProcessingStartDateUtc;
    private MessageTemplate _followUp1Template;
    private bool _originalTemplateActive;
    private int? _originalTemplateDelay;
    private MessageDelayPeriod _originalTemplatePeriod;

    public ProcessAbandonedCartsTaskTests()
    {
        _addressService = GetService<IAddressService>();
        _customerService = GetService<ICustomerService>();
        _messageTemplateService = GetService<IMessageTemplateService>();
        _newsLetterSubscriptionService = GetService<INewsLetterSubscriptionService>();
        _addressRepository = GetService<IRepository<Address>>();
        _customerRepository = GetService<IRepository<Customer>>();
        _customerAddressMappingRepository = GetService<IRepository<CustomerAddressMapping>>();
        _orderRepository = GetService<IRepository<Order>>();
        _queuedEmailRepository = GetService<IRepository<QueuedEmail>>();
        _shoppingCartRepository = GetService<IRepository<ShoppingCartItem>>();
        _storeContext = GetService<IStoreContext>();
        _workflowMessageService = GetService<IWorkflowMessageService>();
        _reminderSettings = GetService<ReminderSettings>();
    }

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _originalAbandonedCartEnabled = _reminderSettings.AbandonedCartEnabled;
        _originalProcessingStartDateUtc = _reminderSettings.ProcessingStartDateUtc;

        _reminderSettings.AbandonedCartEnabled = true;
        _reminderSettings.ProcessingStartDateUtc = null;

        _followUp1Template = (await _messageTemplateService.GetMessageTemplatesByNameAsync(
            MessageTemplateSystemNames.REMINDER_ABANDONED_CART_FOLLOW_UP_1_MESSAGE)).First();

        _originalTemplateActive = _followUp1Template.IsActive;
        _originalTemplateDelay = _followUp1Template.DelayBeforeSend;
        _originalTemplatePeriod = _followUp1Template.DelayPeriod;

        _followUp1Template.IsActive = true;
        _followUp1Template.DelayBeforeSend = 1;
        _followUp1Template.DelayPeriod = MessageDelayPeriod.Hours;
        await _messageTemplateService.UpdateMessageTemplateAsync(_followUp1Template);
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _reminderSettings.AbandonedCartEnabled = _originalAbandonedCartEnabled;
        _reminderSettings.ProcessingStartDateUtc = _originalProcessingStartDateUtc;

        if (_followUp1Template is not null)
        {
            _followUp1Template.IsActive = _originalTemplateActive;
            _followUp1Template.DelayBeforeSend = _originalTemplateDelay;
            _followUp1Template.DelayPeriod = _originalTemplatePeriod;
            await _messageTemplateService.UpdateMessageTemplateAsync(_followUp1Template);
        }

        var dataProvider = GetService<INopDataProvider>();

        foreach (var email in _createdQueuedEmails)
            await dataProvider.DeleteEntityAsync(email);

        foreach (var order in _createdOrders)
            await dataProvider.DeleteEntityAsync(order);

        foreach (var sub in _createdSubscriptions)
            await _newsLetterSubscriptionService.DeleteNewsLetterSubscriptionAsync(sub);

        foreach (var item in _createdCartItems)
            await dataProvider.DeleteEntityAsync(item);

        foreach (var customer in _createdCustomers)
        {
            var addresses = await _customerService.GetAddressesByCustomerIdAsync(customer.Id);
            foreach (var address in addresses)
                await _customerService.RemoveCustomerAddressAsync(customer, address);

            customer.BillingAddressId = null;
            customer.ShippingAddressId = null;
            await _customerRepository.UpdateAsync(customer, false);
            await dataProvider.DeleteEntityAsync(customer);
        }

        foreach (var address in _createdAddresses)
            await dataProvider.DeleteEntityAsync(address);
    }

    private ProcessAbandonedCartsTask CreateTask()
    {
        return new ProcessAbandonedCartsTask(
            _customerService,
            _messageTemplateService,
            _newsLetterSubscriptionService,
            _addressRepository,
            _customerRepository,
            _customerAddressMappingRepository,
            _orderRepository,
            _shoppingCartRepository,
            _storeContext,
            _workflowMessageService,
            _reminderSettings);
    }

    private async Task<(Customer Customer, Address Address)> CreateGuestWithAbandonedCartAsync(string addressEmail, string firstName, string lastName, DateTime cartUpdatedUtc)
    {
        var customer = new Customer
        {
            CustomerGuid = Guid.NewGuid(),
            Active = true,
            CreatedOnUtc = cartUpdatedUtc,
            LastActivityDateUtc = cartUpdatedUtc,
            LastShoppingCartUpdateDateUtc = cartUpdatedUtc
        };
        await _customerRepository.InsertAsync(customer, false);
        _createdCustomers.Add(customer);

        var address = new Address
        {
            FirstName = firstName,
            LastName = lastName,
            Email = addressEmail,
            City = "Wick",
            Address1 = "7 Battery Road",
            ZipPostalCode = "KW1 5HX",
            CountryId = 1,
            CreatedOnUtc = cartUpdatedUtc
        };
        await _addressService.InsertAddressAsync(address);
        _createdAddresses.Add(address);

        await _customerService.InsertCustomerAddressAsync(customer, address);

        var store = await _storeContext.GetCurrentStoreAsync();
        var cartItem = new ShoppingCartItem
        {
            StoreId = store.Id,
            ShoppingCartTypeId = (int)ShoppingCartType.ShoppingCart,
            CustomerId = customer.Id,
            ProductId = 1,
            Quantity = 1,
            CreatedOnUtc = cartUpdatedUtc,
            UpdatedOnUtc = cartUpdatedUtc
        };
        await _shoppingCartRepository.InsertAsync(cartItem, false);
        _createdCartItems.Add(cartItem);

        return (customer, address);
    }

    [Test]
    public async Task ShouldSendAbandonedCartEmailToGuestUsingAddressEmailAndNameFallback()
    {
        var email = $"guest-fallback-{Guid.NewGuid():N}@example.com";
        var (guest, _) = await CreateGuestWithAbandonedCartAsync(email, "Claire", "Barber", DateTime.UtcNow.AddHours(-3));

        var task = CreateTask();
        await task.ExecuteAsync();

        var queuedEmails = _queuedEmailRepository.Table.Where(e => e.To == email).ToList();
        _createdQueuedEmails.AddRange(queuedEmails);

        queuedEmails.Should().HaveCount(1);
        queuedEmails[0].ToName.Should().Be("Claire Barber");
        queuedEmails[0].Subject.Should().Contain("Claire");
        queuedEmails[0].Body.Should().Contain("Claire");

        var updatedGuest = await _customerRepository.GetByIdAsync(guest.Id);
        updatedGuest.LastAbandonedCartFollowUpNumber.Should().Be(1);
        updatedGuest.LastAbandonedCartFollowUpDateUtc.Should().NotBeNull();
    }

    [Test]
    public async Task ShouldSkipGuestWithSyntheticNoEmailAddress()
    {
        var email = $"guest_{Guid.NewGuid():N}@noemail.com";
        var (guest, _) = await CreateGuestWithAbandonedCartAsync(email, "Guest", "User", DateTime.UtcNow.AddHours(-3));

        var task = CreateTask();
        await task.ExecuteAsync();

        var queuedEmails = _queuedEmailRepository.Table.Where(e => e.To == email).ToList();
        _createdQueuedEmails.AddRange(queuedEmails);

        queuedEmails.Should().BeEmpty();

        var updatedGuest = await _customerRepository.GetByIdAsync(guest.Id);
        updatedGuest.LastAbandonedCartFollowUpNumber.Should().BeNull();
    }

    [Test]
    public async Task ShouldSkipGuestWhoseEmailOptedOutOfNewsletter()
    {
        var email = $"guest-optedout-{Guid.NewGuid():N}@example.com";
        var (guest, _) = await CreateGuestWithAbandonedCartAsync(email, "Claire", "OptOut", DateTime.UtcNow.AddHours(-3));

        var store = await _storeContext.GetCurrentStoreAsync();
        var subscriptionType = GetService<IRepository<NewsLetterSubscriptionType>>().Table.First();
        var subscription = new NewsLetterSubscription
        {
            NewsLetterSubscriptionGuid = Guid.NewGuid(),
            Email = email,
            Active = false,
            StoreId = store.Id,
            LanguageId = 1,
            TypeId = subscriptionType.Id,
            CreatedOnUtc = DateTime.UtcNow.AddDays(-1)
        };
        await _newsLetterSubscriptionService.InsertNewsLetterSubscriptionAsync(subscription, publishSubscriptionEvents: false);
        _createdSubscriptions.Add(subscription);

        var task = CreateTask();
        await task.ExecuteAsync();

        var queuedEmails = _queuedEmailRepository.Table.Where(e => e.To == email).ToList();
        _createdQueuedEmails.AddRange(queuedEmails);

        queuedEmails.Should().BeEmpty();

        var updatedGuest = await _customerRepository.GetByIdAsync(guest.Id);
        updatedGuest.LastAbandonedCartFollowUpNumber.Should().BeNull();
    }

    [Test]
    public async Task ShouldSkipGuestWhoCompletedOrderWithSameEmailSinceCartUpdate()
    {
        var email = $"guest-ordered-{Guid.NewGuid():N}@example.com";
        var cartUpdatedUtc = DateTime.UtcNow.AddHours(-3);
        var (guest, address) = await CreateGuestWithAbandonedCartAsync(email, "Claire", "Buyer", cartUpdatedUtc);

        var store = await _storeContext.GetCurrentStoreAsync();
        var order = new Order
        {
            OrderGuid = Guid.NewGuid(),
            StoreId = store.Id,
            CustomerId = guest.Id,
            BillingAddressId = address.Id,
            OrderStatusId = (int)OrderStatus.Processing,
            PaymentStatusId = (int)PaymentStatus.Paid,
            ShippingStatusId = (int)ShippingStatus.NotYetShipped,
            CustomerCurrencyCode = "GBP",
            CurrencyRate = 1m,
            CreatedOnUtc = cartUpdatedUtc.AddMinutes(10),
            CustomOrderNumber = $"TEST-{Guid.NewGuid():N}"[..16]
        };
        await _orderRepository.InsertAsync(order, false);
        _createdOrders.Add(order);

        var task = CreateTask();
        await task.ExecuteAsync();

        var queuedEmails = _queuedEmailRepository.Table.Where(e => e.To == email).ToList();
        _createdQueuedEmails.AddRange(queuedEmails);

        queuedEmails.Should().BeEmpty();

        var updatedGuest = await _customerRepository.GetByIdAsync(guest.Id);
        updatedGuest.LastAbandonedCartFollowUpNumber.Should().BeNull();
    }
}
