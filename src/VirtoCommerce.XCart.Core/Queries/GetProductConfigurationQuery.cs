using System;
using System.Collections.Generic;
using GraphQL;
using GraphQL.Types;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Core.Queries;

public class GetProductConfigurationQuery : Query<ProductConfigurationQueryResponse>, ICartProductContainerRequest
{
    public string ConfigurableProductId { get; set; }

    public IList<string> SectionIds { get; set; } = [];

    public string StoreId { get; set; }

    public string UserId { get; set; }

    public string OrganizationId { get; set; }

    public string CurrencyCode { get; set; }

    public string CultureName { get; set; }

    public Store Store { get; set; }

    public IList<string> IncludeFields { get; set; } = Array.Empty<string>();

    public override IEnumerable<QueryArgument> GetArguments()
    {
        yield return Argument<NonNullGraphType<StringGraphType>>(nameof(ConfigurableProductId));

        yield return Argument<NonNullGraphType<StringGraphType>>(nameof(StoreId), description: "Store Id");
        var userIdArgument = Argument<StringGraphType>(nameof(UserId), description: "User Id");
        userIdArgument.DeprecationReason = "Ignored: the prices are always those of the current user.";
        yield return userIdArgument;
        yield return Argument<StringGraphType>(nameof(CultureName), description: "Currency code (\"USD\")");
        yield return Argument<StringGraphType>(nameof(CurrencyCode), description: "Culture name (\"en-US\")");
    }

    public override void Map(IResolveFieldContext context)
    {
        ConfigurableProductId = context.GetArgument<string>(nameof(ConfigurableProductId));

        StoreId = context.GetArgument<string>(nameof(StoreId));
        // Prices are personal: always the caller's, never those of a user named in the request.
        UserId = context.GetCurrentUserId();
        OrganizationId = context.GetCurrentOrganizationId();
        CultureName = context.GetArgument<string>(nameof(CultureName));
        CurrencyCode = context.GetArgument<string>(nameof(CurrencyCode));
    }
}
