using System;
using System.Threading.Tasks;
using GraphQL;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCart.Data.Authorization;

namespace VirtoCommerce.XCart.Data.Queries;

public class GetPricesSumQueryBuilder : QueryBuilder<GetPricesSumQuery, ExpPricesSum, PricesSumType>
{
    public GetPricesSumQueryBuilder(IAuthorizationService authorizationService)
        : base(authorizationService)
    {
    }

    [Obsolete("Use the constructor without IMediator. The mediator is resolved from context.RequestServices per request.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
    public GetPricesSumQueryBuilder(IMediator mediator, IAuthorizationService authorizationService)
        : this(authorizationService)
    {
    }

    protected override string Name => "pricesSum";

    protected override async Task<ExpPricesSum> GetResponseAsync(IResolveFieldContext<object> context, GetPricesSumQuery request)
    {
        var response = await base.GetResponseAsync(context, request);

        if (response?.CartAggregate != null)
        {
            await Authorize(context, response.CartAggregate.Cart, new CanAccessCartAuthorizationRequirement());
        }

        return response;
    }
}
