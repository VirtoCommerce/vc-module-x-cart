using System.Threading.Tasks;
using GraphQL;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Schemas;

namespace VirtoCommerce.XCart.Data.Commands;

public class AddSavedPaymentMethodCommandBuilder(IAuthorizationService authorizationService)
    : SavedPaymentMethodCommandBuilder<AddSavedPaymentMethodCommand, InputAddSavedPaymentMethodType>(authorizationService)
{
    protected override string Name => "addSavedPaymentMethod";

    protected override Task BeforeMediatorSend(IResolveFieldContext<object> context, AddSavedPaymentMethodCommand request)
    {
        request.OrganizationId = context.GetCurrentOrganizationId();
        return base.BeforeMediatorSend(context, request);
    }
}
