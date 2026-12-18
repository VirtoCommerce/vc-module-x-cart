using GraphQL.Types;

namespace VirtoCommerce.XCart.Core.Schemas;

public class ProductsPricesSumType : PricesSumType
{
    public ProductsPricesSumType()
    {
        ExtendableField<NonNullGraphType<ListGraphType<NonNullGraphType<PricesSumItemType>>>>("items",
            "Prices of each line",
            resolve: context => context.Source.Items);

        ExtendableField<NonNullGraphType<ListGraphType<NonNullGraphType<ValidationErrorType>>>>("validationErrors",
            "Errors of the items the cart would not accept",
            resolve: context => context.Source.ValidationErrors);
    }
}
