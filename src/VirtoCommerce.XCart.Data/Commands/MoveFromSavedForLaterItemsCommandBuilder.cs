using System;
using System.Threading.Tasks;
using GraphQL;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Security.Authorization;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Authorization;
using VirtoCommerce.XCart.Data.Schemas;

using VirtoCommerce.XCart.Data.Extensions;
using XCartSettings = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;
using static VirtoCommerce.XCart.Core.ModuleConstants;

namespace VirtoCommerce.XCart.Data.Commands;

public class MoveFromSavedForLaterItemsCommandBuilder(IAuthorizationService authorizationService, ICartAggregateRepository cartRepository, IDistributedLock distributedLock)
    : CommandBuilder<MoveFromSavedForLaterItemsCommand, CartAggregateWithList, InputSaveForLaterType, CartWithListType>(authorizationService)
{
    protected override string Name => "moveFromSavedForLater";

    protected override MoveFromSavedForLaterItemsCommand GetRequest(IResolveFieldContext<object> context)
    {
        var result = base.GetRequest(context)
            ?? throw new ExecutionError($"The '{SchemaConstants.CommandName}' argument is required.") { Code = Constants.ValidationErrorCode };

        result.UserId = context.GetCurrentUserId();
        result.OrganizationId = context.GetCurrentOrganizationId();

        return result;
    }

    protected override async Task<CartAggregateWithList> GetResponseAsync(IResolveFieldContext<object> context, MoveFromSavedForLaterItemsCommand request)
    {
        await using var handle = await distributedLock.AcquireForGraphQLAsync($"{PurchaseSchema.CartPrefix}:{request.UserId}", context);
        return await base.GetResponseAsync(context, request);
    }

    protected override async Task BeforeMediatorSend(IResolveFieldContext<object> context, MoveFromSavedForLaterItemsCommand request)
    {
        await base.BeforeMediatorSend(context, request);
        await context.EnsureRequestSizeAsync(request.LineItemIds, XCartSettings.MaxItemsPerRequest);

        if (!context.IsAuthenticated())
        {
            throw AuthorizationError.AnonymousAccessDenied();
        }

        var cart = await cartRepository.GetCartByIdAsync(request.CartId);

        if (cart == null)
        {
            throw new OperationCanceledException("Cart not found");
        }

        await Authorize(context, cart.Cart, new CanAccessCartAuthorizationRequirement());

        request.Cart = cart;
    }

    protected override async Task AfterMediatorSend(IResolveFieldContext<object> context, MoveFromSavedForLaterItemsCommand request, CartAggregateWithList response)
    {
        await base.AfterMediatorSend(context, request, response);

        context.SetExpandedObjectGraph(response.Cart);
        context.SetExpandedObjectGraph(response.List);
    }
}
