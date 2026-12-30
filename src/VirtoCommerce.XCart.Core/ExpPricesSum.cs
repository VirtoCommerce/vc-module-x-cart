using System.Collections.Generic;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Core
{
    public class ExpPricesSum
    {
        public decimal Total { get; set; }

        public decimal DiscountTotal { get; set; }

        public decimal ExtendedPriceTotal { get; set; }

        public Currency Currency { get; set; }

        public IList<ExpPricesSumItem> Items { get; set; } = new List<ExpPricesSumItem>();

        public IList<CartValidationError> ValidationErrors { get; set; } = new List<CartValidationError>();
    }
}
