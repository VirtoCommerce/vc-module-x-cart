using VirtoCommerce.CoreModule.Core.Currency;

namespace VirtoCommerce.XCart.Core;

public class ExpPricesSumItem
{
    public string ProductId { get; set; }

    public int Quantity { get; set; }

    public decimal ListPrice { get; set; }

    public decimal SalePrice { get; set; }

    public decimal PlacedPrice { get; set; }

    public decimal ExtendedPrice { get; set; }

    public decimal ListTotal { get; set; }

    public bool ShowPlacedPrice { get; set; }

    public Currency Currency { get; set; }
}
