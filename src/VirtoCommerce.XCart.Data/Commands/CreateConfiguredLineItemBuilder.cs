using System.Threading.Tasks;
using GraphQL;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCatalog.Core.Authorization;

namespace VirtoCommerce.XCart.Data.Commands;

public class CreateConfiguredLineItemBuilder : CommandBuilder<CreateConfiguredLineItemCommand, ExpConfigurationLineItem, InputCreateConfiguredLineItemCommand, ConfigurationLineItemType>
{
    private readonly IStoreService _storeService;

    public CreateConfiguredLineItemBuilder(IAuthorizationService authorizationService, IStoreService storeService)
        : base(authorizationService)
    {
        _storeService = storeService;
    }

    protected override string Name => "createConfiguredLineItem";

    protected override async Task BeforeMediatorSend(IResolveFieldContext<object> context, CreateConfiguredLineItemCommand request)
    {
        request.UserId = context.GetCurrentUserId();
        request.OrganizationId = context.GetCurrentOrganizationId();
        request.EvaluatePromotions = true;

        var store = await _storeService.GetByIdAsync(request.StoreId);
        await Authorize(context, store, new CanAccessStoreAuthorizationRequirement());

        await base.BeforeMediatorSend(context, request);
    }
}
