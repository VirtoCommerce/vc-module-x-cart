using GraphQL.Types;
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Core.Schemas;

public class InputPricesSumItemType : InputObjectGraphType<NewCartItem>
{
    public InputPricesSumItemType()
    {
        Field(x => x.ProductId, nullable: false).Description("Product Id");
        Field(x => x.Quantity, nullable: false).Description("Product quantity");
    }
}
