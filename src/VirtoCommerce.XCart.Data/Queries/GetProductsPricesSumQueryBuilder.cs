using System.Threading.Tasks;
using GraphQL;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCart.Data.Extensions;
using XCartSettings = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Data.Queries;

public class GetProductsPricesSumQueryBuilder : QueryBuilder<GetProductsPricesSumQuery, ExpPricesSum, ProductsPricesSumType>
{
    public GetProductsPricesSumQueryBuilder(IAuthorizationService authorizationService)
        : base(authorizationService)
    {
    }

    protected override string Name => "productsPricesSum";

    protected override async Task BeforeMediatorSend(IResolveFieldContext<object> context, GetProductsPricesSumQuery request)
    {
        await base.BeforeMediatorSend(context, request);
        await context.EnsureRequestSizeAsync(request.Items, XCartSettings.MaxItemsPerRequest);
    }
}
