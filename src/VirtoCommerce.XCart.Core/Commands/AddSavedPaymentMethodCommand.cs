using System.Collections.Generic;
using MediatR;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Core.Commands;

public class AddSavedPaymentMethodCommand : IRequest<AddSavedPaymentMethodResult>, ISavedPaymentMethodRequest
{
    public string StoreId { get; set; }
    public string PaymentMethodCode { get; set; }
    public IList<KeyValue> Parameters { get; set; }
    public bool? SetDefault { get; set; }
    public string UserId { get; set; }
    public string OrganizationId { get; set; }
}
