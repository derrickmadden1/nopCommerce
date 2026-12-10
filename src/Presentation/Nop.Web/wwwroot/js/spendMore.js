(function () {
   if (window.spendMoreInitialized) return;
   window.spendMoreInitialized = true;

   function updateSpendMoreMessage() {
      // Remove any existing message rows first to avoid duplicates
      $(".spend-more-row").remove();

      var totalInfo = $(".total-info").first();
      if (totalInfo.length === 0) return;

      // Check if "Pick up in store" is selected
      // Use .attr() instead of .data() to handle dynamic updates more reliably
      var isPickupInStore = totalInfo.attr("data-is-pickup-in-store") === "true";
      if (isPickupInStore) {
         return;
      }

      var freeShippingEnabled = totalInfo.attr("data-free-shipping-enabled");
      if (freeShippingEnabled === "false") {
         return;
      }

      var isSelectedEligible = totalInfo.attr("data-selected-shipping-eligible") !== "false";
      if (!isSelectedEligible) {
         return;
      }

      var threshold = parseFloat(totalInfo.attr("data-free-shipping-value"));
      if (isNaN(threshold) || threshold <= 0) {
         threshold = 40;
      }

      var eligibleMethods = (totalInfo.attr("data-free-shipping-methods") || "").trim();

      function parseValue(selector) {
         var element = totalInfo.find(selector + " .value-summary");
         if (element.length === 0) return 0;
         // Remove all non-numeric characters except for decimal point and minus sign
         var text = element[0].innerText.replace(/[^\d.-]/g, "");
         return parseFloat(text) || 0;
      }

      var subtotal = parseValue(".order-subtotal");
      var subtotalDiscount = parseValue(".order-subtotal-discount");
      var orderTotalDiscount = parseValue(".discount-total");

      var effectiveSubtotal = subtotal + subtotalDiscount + orderTotalDiscount;
      // nopCommerce evaluates free shipping strictly over X (subTotal > FreeShippingOverXValue).
      // When X ends in .99 (e.g. 39.99 for £40.00+), the minimum qualifying subtotal is X + 0.01.
      var qualifyingSubtotal = (Math.round(threshold * 100) % 100 === 99)
         ? Math.round((threshold + 0.01) * 100) / 100
         : threshold;
      var spendMore = Math.round((qualifyingSubtotal - effectiveSubtotal) * 100) / 100;
      var deliveryLabel = eligibleMethods ? (eligibleMethods + ' delivery') : 'delivery';
      var spendMoreMessage = eligibleMethods
         ? 'Free ' + deliveryLabel + ' on orders over £' + threshold.toFixed(2)
         : 'Free delivery on all orders over £' + threshold.toFixed(2);

      if (spendMore <= 10) {
         if (spendMore <= 0) {
            spendMoreMessage = eligibleMethods ? 'Free ' + deliveryLabel : 'Free delivery';
         } else {
            spendMoreMessage = 'Spend another £' + spendMore.toFixed(2) + ' for free ' + deliveryLabel;
         }
      }

      totalInfo.find(".order-total").after('<tr class="spend-more-row"><td colspan="2">' + spendMoreMessage + '</td></tr>');
   }

   window.updateSpendMoreMessage = updateSpendMoreMessage;

   $(document).ready(function () {
      updateSpendMoreMessage();
   });

   $(document).on("ordertotals:updated", function () {
      updateSpendMoreMessage();
   });

   // Re-run when the cart is updated via AJAX
   $(document).ajaxComplete(function (event, xhr, settings) {
      // Trigger for any ShoppingCart or Shipping related updates
      var url = (settings && settings.url ? settings.url : "").toLowerCase();
      if (url.indexOf("shoppingcart") !== -1 ||
         url.indexOf("estimateshipping") !== -1 ||
         url.indexOf("checkout") !== -1) {
         // Delay slightly to ensure DOM is fully updated and rendered
         setTimeout(updateSpendMoreMessage, 200);
      }
   });
})();