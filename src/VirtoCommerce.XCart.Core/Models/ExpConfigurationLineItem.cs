using System.Linq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CoreModule.Core.Currency;

namespace VirtoCommerce.XCart.Core.Models
{
    public class ExpConfigurationLineItem
    {
        public string StoreId { get; set; }
        public string UserId { get; set; }
        public string CultureName { get; set; }

        public LineItem Item { get; set; }
        public Currency Currency { get; set; }

        public string Id { get; set; }
        public string Text { get; set; }
        public int Quantity { get; set; }
        public bool IsDefault { get; set; }

        /// <summary>
        /// Price of the selected options for one configured item, without the configurable product's own price.
        /// </summary>
        public virtual decimal? OptionsPrice => Item?.ConfigurationItems?
            .Where(x => x.SelectedForCheckout)
            .Sum(x => x.ExtendedPrice);
    }
}
