using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Reminders;
using Nop.Data;
using Nop.Services.Customers;
using Nop.Services.Messages;
using Nop.Services.ScheduleTasks;

namespace Nop.Services.Reminders;

/// <summary>
/// Represents a task to process abandoned carts 
/// </summary>
public partial class ProcessAbandonedCartsTask : IScheduleTask
{
    #region Fields

    protected readonly ICustomerService _customerService;
    protected readonly IMessageTemplateService _messageTemplateService;
    protected readonly INewsLetterSubscriptionService _newsLetterSubscriptionService;
    protected readonly IRepository<Address> _addressRepository;
    protected readonly IRepository<Customer> _customerRepository;
    protected readonly IRepository<CustomerAddressMapping> _customerAddressMappingRepository;
    protected readonly IRepository<Order> _orderRepository;
    protected readonly IRepository<ShoppingCartItem> _shoppingCartRepository;
    protected readonly IStoreContext _storeContext;
    protected readonly IWorkflowMessageService _workflowMessageService;
    protected readonly ReminderSettings _reminderSettings;

    #endregion

    #region Ctor

    public ProcessAbandonedCartsTask(ICustomerService customerService,
        IMessageTemplateService messageTemplateService,
        INewsLetterSubscriptionService newsLetterSubscriptionService,
        IRepository<Address> addressRepository,
        IRepository<Customer> customerRepository,
        IRepository<CustomerAddressMapping> customerAddressMappingRepository,
        IRepository<Order> orderRepository,
        IRepository<ShoppingCartItem> shoppingCartRepository,
        IStoreContext storeContext,
        IWorkflowMessageService workflowMessageService,
        ReminderSettings reminderSettings)
    {
        _customerService = customerService;
        _messageTemplateService = messageTemplateService;
        _newsLetterSubscriptionService = newsLetterSubscriptionService;
        _addressRepository = addressRepository;
        _customerRepository = customerRepository;
        _customerAddressMappingRepository = customerAddressMappingRepository;
        _orderRepository = orderRepository;
        _shoppingCartRepository = shoppingCartRepository;
        _storeContext = storeContext;
        _workflowMessageService = workflowMessageService;
        _reminderSettings = reminderSettings;
    }

    #endregion

    #region Utilities

    protected virtual bool IsDeliverableEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        var trimmed = email.Trim();
        return CommonHelper.IsValidEmail(trimmed) &&
            !trimmed.EndsWith("@noemail.com", StringComparison.OrdinalIgnoreCase);
    }

    protected virtual async Task<string> ResolveContactEmailAsync(Customer customer)
    {
        if (IsDeliverableEmail(customer.Email))
            return customer.Email.Trim();

        if (customer.BillingAddressId.HasValue)
        {
            var billingAddress = await _addressRepository.GetByIdAsync(customer.BillingAddressId.Value);
            if (IsDeliverableEmail(billingAddress?.Email))
                return billingAddress.Email.Trim();
        }

        if (customer.ShippingAddressId.HasValue)
        {
            var shippingAddress = await _addressRepository.GetByIdAsync(customer.ShippingAddressId.Value);
            if (IsDeliverableEmail(shippingAddress?.Email))
                return shippingAddress.Email.Trim();
        }

        var customerAddresses = await _customerService.GetAddressesByCustomerIdAsync(customer.Id);
        var fallbackAddress = customerAddresses
            .OrderByDescending(address => address.Id)
            .FirstOrDefault(address => IsDeliverableEmail(address.Email));

        return fallbackAddress?.Email?.Trim();
    }

    protected virtual async Task<bool> HasRecentOrderForEmailAsync(string email, DateTime sinceUtc)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        return await (from o in _orderRepository.Table
            join billing in _addressRepository.Table on o.BillingAddressId equals billing.Id
            join c in _customerRepository.Table on o.CustomerId equals c.Id
            where !o.Deleted
                && o.OrderStatusId != (int)OrderStatus.Cancelled
                && o.CreatedOnUtc >= sinceUtc
                && ((billing.Email != null && billing.Email.ToLower() == normalizedEmail)
                    || (c.Email != null && c.Email.ToLower() == normalizedEmail))
            select o.Id).AnyAsync();
    }

    #endregion

    #region Methods

    /// <summary>
    /// Executes a task
    /// </summary>
    public virtual async Task ExecuteAsync()
    {
        if (!_reminderSettings.AbandonedCartEnabled)
            return;

        var messageTemplates = new LinkedList<MessageTemplate>(await NopReminderDefaults.AbandonedCarts.FollowUpList
            .SelectManyAwait(async followUp => await _messageTemplateService.GetMessageTemplatesByNameAsync(followUp))
            .Where(template => template.IsActive && template.DelayBeforeSend is not null)
            .ToListAsync());

        if (!messageTemplates.Any())
            return;

        var followUpDates = messageTemplates
            .DistinctBy(template => template.Name)
            .ToDictionary(
                mt => mt.Name,
                mt => DateTime.UtcNow - TimeSpan.FromHours(mt.DelayPeriod.ToHours(mt.DelayBeforeSend.Value)));

        //inactive follow-ups have no date, so customers waiting for them are not selected
        var followUp1Date = followUpDates.TryGetValue(MessageTemplateSystemNames.REMINDER_ABANDONED_CART_FOLLOW_UP_1_MESSAGE, out var date1) ? date1 : (DateTime?)null;
        var followUp2Date = followUpDates.TryGetValue(MessageTemplateSystemNames.REMINDER_ABANDONED_CART_FOLLOW_UP_2_MESSAGE, out var date2) ? date2 : (DateTime?)null;
        var followUp3Date = followUpDates.TryGetValue(MessageTemplateSystemNames.REMINDER_ABANDONED_CART_FOLLOW_UP_3_MESSAGE, out var date3) ? date3 : (DateTime?)null;

        //get registered and guest customers with abandoned carts who have an email on their account or address
        var customersWithItems =
            from c in _customerRepository.Table
            join cartItem in _shoppingCartRepository.Table on c.Id equals cartItem.CustomerId
            where !c.Deleted && !c.IsSystemAccount
                && (
                    !string.IsNullOrEmpty(c.Email)
                    || (c.BillingAddressId != null && _addressRepository.Table.Any(a => a.Id == c.BillingAddressId && !string.IsNullOrEmpty(a.Email)))
                    || (c.ShippingAddressId != null && _addressRepository.Table.Any(a => a.Id == c.ShippingAddressId && !string.IsNullOrEmpty(a.Email)))
                    || (from cam in _customerAddressMappingRepository.Table
                        join a in _addressRepository.Table on cam.AddressId equals a.Id
                        where cam.CustomerId == c.Id && !string.IsNullOrEmpty(a.Email)
                        select a.Id).Any()
                )
                && c.LastShoppingCartUpdateDateUtc != null
                && (_reminderSettings.ProcessingStartDateUtc == null || c.LastShoppingCartUpdateDateUtc >= _reminderSettings.ProcessingStartDateUtc)
                && (
                    ((c.LastAbandonedCartFollowUpNumber == null || c.LastAbandonedCartFollowUpNumber == 0) && followUp1Date != null && c.LastShoppingCartUpdateDateUtc < followUp1Date)
                    || (c.LastAbandonedCartFollowUpNumber == 1 && followUp2Date != null && c.LastAbandonedCartFollowUpDateUtc < followUp2Date)
                    || (c.LastAbandonedCartFollowUpNumber == 2 && followUp3Date != null && c.LastAbandonedCartFollowUpDateUtc < followUp3Date)
                )
                && (cartItem.ShoppingCartTypeId == (int)ShoppingCartType.ShoppingCart || cartItem.ShoppingCartTypeId == (int)ShoppingCartType.Stash)
            select new { Customer = c, CartItem = cartItem };

        var store = await _storeContext.GetCurrentStoreAsync();
        var processedEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        //page by customer identifier rather than by skipping rows: followed up customers drop out of the query,
        //so skipping would pass over unprocessed ones, and a customer's cart must not be split across batches
        var lastCustomerId = 0;
        while (true)
        {
            var customerIds = customersWithItems
                .Select(item => item.Customer.Id)
                .Where(customerId => customerId > lastCustomerId)
                .Distinct()
                .OrderBy(customerId => customerId)
                .Take(NopReminderDefaults.ProcessingBatchSize)
                .ToList();

            if (!customerIds.Any())
                break;

            lastCustomerId = customerIds.Last();

            var customersWithItemsPaged = customersWithItems.Where(item => customerIds.Contains(item.Customer.Id)).ToList();

            //get customers with abandoned carts for the current store
            var customersWithCart = customersWithItemsPaged
                .GroupBy(customerItem => customerItem.Customer.Id)
                .Select(group => new
                {
                    Customer = group.Select(item => item.Customer).FirstOrDefault(customer => customer.Id == group.Key),
                    Cart = group
                        .Select(item => item.CartItem)
                        .DistinctBy(item => item.Id)
                        .ToList()
                })
                .Where(customer => customer.Cart.Any())
                .ToList();

            var followedUpCustomers = new List<Customer>();
            try
            {
                foreach (var customerInfo in customersWithCart)
                {
                    var customer = customerInfo.Customer;
                    var nextFollowUpNumber = (customer.LastAbandonedCartFollowUpNumber ?? 0) + 1;

                    var followUpMessage = messageTemplates
                        .FirstOrDefault(template => template.Name == NopReminderDefaults.AbandonedCarts.FollowUpList[nextFollowUpNumber - 1]);

                    if (followUpMessage is null)
                        continue;

                    var contactEmail = await ResolveContactEmailAsync(customer);
                    if (string.IsNullOrEmpty(contactEmail))
                        continue;

                    if (!processedEmails.Add(contactEmail))
                        continue;

                    //respect newsletter opt-outs
                    var subscriptions = await _newsLetterSubscriptionService.GetNewsLetterSubscriptionsByEmailAsync(contactEmail, store.Id);
                    if (subscriptions.Any(subscription => !subscription.Active))
                        continue;

                    //skip if this email already completed an order since updating the abandoned cart
                    if (customer.LastShoppingCartUpdateDateUtc.HasValue &&
                        await HasRecentOrderForEmailAsync(contactEmail, customer.LastShoppingCartUpdateDateUtc.Value))
                        continue;

                    var emailIds = await _workflowMessageService.SendAbandonedCartFollowUpCustomerNotificationAsync(customer, customerInfo.Cart, followUpMessage.Name);

                    //the follow up has been sent
                    if (emailIds.Any())
                    {
                        customer.LastAbandonedCartFollowUpNumber = nextFollowUpNumber;
                        customer.LastAbandonedCartFollowUpDateUtc = DateTime.UtcNow;
                        followedUpCustomers.Add(customer);
                    }
                }
            }
            finally
            {
                await _customerRepository.UpdateAsync(followedUpCustomers);
            }

            if (customerIds.Count < NopReminderDefaults.ProcessingBatchSize)
                break;
        }
    }

    #endregion
}