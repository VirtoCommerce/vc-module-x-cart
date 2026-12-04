using VirtoCommerce.CoreModule.Core.Currency;

namespace VirtoCommerce.XCart.Core
{
    public class ExpPricesSum
    {
        public decimal Total { get; set; }

        public decimal DiscountTotal { get; set; }

        public Currency Currency { get; set; }

        /// <summary>
        /// The cart the sum is calculated from, to authorize the caller. Not part of the response.
        /// </summary>
        public CartAggregate CartAggregate { get; set; }
    }
}
