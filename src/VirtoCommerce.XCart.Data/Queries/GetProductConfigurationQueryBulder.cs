using System;
using System.Linq;
using System.Threading.Tasks;
using GraphQL;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCatalog.Core.Authorization;
using VirtoCommerce.XCatalog.Core.Queries;

namespace VirtoCommerce.XCatalog.Data.Queries;

public class GetProductConfigurationQueryBuilder : QueryBuilder<GetProductConfigurationQuery, ProductConfigurationQueryResponse, ConfigurationQueryResponseType>
{
    protected override string Name => "productConfiguration";

    private readonly IStoreService _storeService;
    private readonly ICurrencyService _currencyService;

    public GetProductConfigurationQueryBuilder(
        IAuthorizationService authorizationService,
        IStoreService storeService,
        ICurrencyService currencyService)
        : base(authorizationService)
    {
        _storeService = storeService;
        _currencyService = currencyService;
    }

    [Obsolete("Use the constructor without IMediator. The mediator is resolved from context.RequestServices per request.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
    public GetProductConfigurationQueryBuilder(
        IMediator mediator,
        IAuthorizationService authorizationService,
        IStoreService storeService,
        ICurrencyService currencyService)
        : this(authorizationService, storeService, currencyService)
    {
    }

    protected override async Task BeforeMediatorSend(IResolveFieldContext<object> context, GetProductConfigurationQuery request)
    {
        await base.BeforeMediatorSend(context, request);

        request.IncludeFields = context.SubFields?.Values.GetAllNodesPaths(context).ToArray() ?? [];

        if (!string.IsNullOrEmpty(request.StoreId))
        {
            var store = await _storeService.GetByIdAsync(request.StoreId);
            request.Store = store;
            context.UserContext["store"] = store;
            context.UserContext["catalog"] = store?.Catalog;
        }

        context.CopyArgumentsToUserContext();

        var currencies = await _currencyService.GetAllCurrenciesAsync();
        context.SetCurrencies(currencies, request.CultureName);

        await Authorize(context, request.Store, new CanAccessStoreAuthorizationRequirement());
    }

    protected override async Task<ProductConfigurationQueryResponse> GetResponseAsync(IResolveFieldContext<object> context, GetProductConfigurationQuery request)
    {
        if (request.Store is null || !await IsProductVisibleInStore(context, request))
        {
            return AbstractTypeFactory<ProductConfigurationQueryResponse>.TryCreateInstance();
        }

        return await base.GetResponseAsync(context, request);
    }

    private static async Task<bool> IsProductVisibleInStore(IResolveFieldContext<object> context, GetProductConfigurationQuery request)
    {
        var productsQuery = new LoadProductsQuery
        {
            StoreId = request.StoreId,
            ObjectIds = [request.ConfigurableProductId],
            UserId = request.UserId,
            OrganizationId = request.OrganizationId,
            CurrencyCode = request.CurrencyCode,
            CultureName = request.CultureName,
            IncludeFields = ["id"],
            EvaluatePromotions = false,
        };

        var response = await context.GetMediator().Send(productsQuery);

        return response.Products.Count > 0;
    }
}
