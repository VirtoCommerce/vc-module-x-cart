using System;
using System.Collections.Generic;
using GraphQL;
using GraphQL.Types;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Schemas;

namespace VirtoCommerce.XCart.Core.Queries;

public class GetProductsPricesSumQuery : Query<ExpPricesSum>
{
    public string StoreId { get; set; }
    public string UserId { get; set; }
    public string OrganizationId { get; set; }
    public string CurrencyCode { get; set; }
    public string CultureName { get; set; }

    public IList<NewCartItem> Items { get; set; } = Array.Empty<NewCartItem>();

    public override IEnumerable<QueryArgument> GetArguments()
    {
        yield return Argument<NonNullGraphType<StringGraphType>>(nameof(StoreId), description: "Store Id");
        yield return Argument<NonNullGraphType<StringGraphType>>(nameof(CurrencyCode), description: "Currency code (\"USD\")");
        yield return Argument<StringGraphType>(nameof(CultureName), description: "Culture name (\"en-Us\")");

        yield return Argument<NonNullGraphType<ListGraphType<NonNullGraphType<InputPricesSumItemType>>>>(nameof(Items), description: "Products and quantities");
    }

    public override void Map(IResolveFieldContext context)
    {
        StoreId = context.GetArgument<string>(nameof(StoreId));
        UserId = context.GetCurrentUserId();
        OrganizationId = context.GetCurrentOrganizationId();
        CurrencyCode = context.GetArgument<string>(nameof(CurrencyCode));
        CultureName = context.GetArgument<string>(nameof(CultureName));

        Items = context.GetArgument<IList<NewCartItem>>(nameof(Items));
    }
}
