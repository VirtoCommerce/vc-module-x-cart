using System;
using System.Threading.Tasks;
using GraphQL;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCart.Data.Authorization;
using VirtoCommerce.XCart.Data.Extensions;
using XCartSettings = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;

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

    protected override async Task BeforeMediatorSend(IResolveFieldContext<object> context, GetPricesSumQuery request)
    {
        await base.BeforeMediatorSend(context, request);
        await context.EnsureRequestSizeAsync(request.Items, XCartSettings.MaxItemsPerRequest);

        // Items are priced for the caller, never for a user the caller names.
        request.UserId = context.GetCurrentUserId();

        // Authorized before any pricing work; a cart that is not found yields an empty sum.
        var cartService = context.RequestServices.GetRequiredService<IShoppingCartService>();
        var cart = string.IsNullOrEmpty(request.CartId) ? null : await cartService.GetByIdAsync(request.CartId, CartResponseGroup.Default.ToString());
        if (cart != null)
        {
            await Authorize(context, cart, new CanAccessCartAuthorizationRequirement());
        }
    }
}
