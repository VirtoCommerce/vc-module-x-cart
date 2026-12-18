using GraphQL.Types;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Schemas;

namespace VirtoCommerce.XCart.Core.Schemas;

public class PricesSumItemType : ExtendableGraphType<ExpPricesSumItem>
{
    public PricesSumItemType()
    {
        Field(x => x.ProductId, nullable: false).Description("Product Id");
        Field(x => x.Quantity, nullable: false).Description("Product quantity");

        Field<NonNullGraphType<MoneyType>>("listPrice")
            .Description("List price for the quantity")
            .Resolve(context => context.Source.ListPrice.ToMoney(context.Source.Currency));

        Field<NonNullGraphType<MoneyType>>("salePrice")
            .Description("Sale price for the quantity")
            .Resolve(context => context.Source.SalePrice.ToMoney(context.Source.Currency));

        Field<NonNullGraphType<MoneyType>>("placedPrice")
            .Description("Price per item after discounts")
            .Resolve(context => context.Source.PlacedPrice.ToMoney(context.Source.Currency));

        Field<NonNullGraphType<MoneyType>>("extendedPrice")
            .Description("Line total")
            .Resolve(context => context.Source.ExtendedPrice.ToMoney(context.Source.Currency));

        Field<NonNullGraphType<MoneyType>>("listTotal")
            .Description("Line total at the list price")
            .Resolve(context => context.Source.ListTotal.ToMoney(context.Source.Currency));

        Field(x => x.ShowPlacedPrice, nullable: false).Description("Indicates whether the PlacedPrice should be visible to the customer");
    }
}
