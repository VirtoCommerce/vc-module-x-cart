using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using VirtoCommerce.PaymentModule.Core.Model;
using VirtoCommerce.PaymentModule.Core.Model.Search;
using VirtoCommerce.PaymentModule.Core.Services;
using VirtoCommerce.PaymentModule.Model.Requests;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;

namespace VirtoCommerce.XCart.Data.Queries;

/// <summary>
/// The store's active payment methods that can save cards, each initialized for a card saved without an order
/// (<see cref="ProcessPaymentRequest.StoreForFutureUse"/>), so the storefront can load the provider's card form.
/// The request carries the store and the signed-in user, as a payment's would, but no order or payment.
/// </summary>
public class GetCardPaymentMethodsQueryHandler(
    IPaymentMethodsSearchService paymentMethodsSearchService,
    IStoreService storeService,
    ILogger<GetCardPaymentMethodsQueryHandler> logger)
    : IQueryHandler<GetCardPaymentMethodsQuery, IList<CardPaymentMethod>>
{
    private const int MaxPaymentMethods = 50;

    public virtual async Task<IList<CardPaymentMethod>> Handle(GetCardPaymentMethodsQuery request, CancellationToken cancellationToken)
    {
        var criteria = AbstractTypeFactory<PaymentMethodsSearchCriteria>.TryCreateInstance();
        criteria.StoreId = request.StoreId;
        criteria.IsActive = true;
        criteria.Take = MaxPaymentMethods;

        var paymentMethods = (await paymentMethodsSearchService.SearchAsync(criteria)).Results
            .Where(x => x is ISupportStoredCredentialFlow)
            .OrderBy(x => x.Priority)
            .ToList();

        var store = paymentMethods.Count > 0 ? await storeService.GetByIdAsync(request.StoreId) : null;

        var result = new List<CardPaymentMethod>();
        foreach (var paymentMethod in paymentMethods)
        {
            var cardPaymentMethod = await InitializeAsync(paymentMethod, request, store, cancellationToken);
            if (cardPaymentMethod != null)
            {
                result.Add(cardPaymentMethod);
            }
        }

        return result;
    }

    protected virtual async Task<CardPaymentMethod> InitializeAsync(PaymentMethod paymentMethod, GetCardPaymentMethodsQuery request, Store store, CancellationToken cancellationToken)
    {
        try
        {
            var initialization = await paymentMethod.ProcessPaymentAsync(CreateCardFormRequest(request, store), cancellationToken);

            if (initialization?.IsSuccess == false)
            {
                return null;
            }

            var result = AbstractTypeFactory<CardPaymentMethod>.TryCreateInstance();
            result.PaymentMethodCode = paymentMethod.Code;
            result.Name = GetName(paymentMethod, GetCultureName(request, store));
            result.LogoUrl = paymentMethod.LogoUrl;
            result.PublicParameters = initialization?.PublicParameters ?? new Dictionary<string, string>();
            return result;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Payment method {PaymentMethodCode} can't prepare a card form without an order", paymentMethod.Code);
            return null;
        }
    }

    /// <summary>
    /// The request a payment method gets to prepare its card form: the store (for its URL, languages and settings) and the
    /// customer the card is for (<see cref="ProcessPaymentRequest.StoredCredentialCustomerId"/>), with no order.
    /// </summary>
    protected virtual ProcessPaymentRequest CreateCardFormRequest(GetCardPaymentMethodsQuery request, Store store)
    {
        return new ProcessPaymentRequest
        {
            StoreId = request.StoreId,
            Store = store,
            CultureName = GetCultureName(request, store),
            StoredCredentialCustomerId = request.UserId,
            StoreForFutureUse = true,
        };
    }

    private static string GetCultureName(GetCardPaymentMethodsQuery request, Store store)
    {
        return string.IsNullOrEmpty(request.CultureName) ? store?.DefaultLanguage : request.CultureName;
    }

    private static string GetName(PaymentMethod paymentMethod, string cultureName)
    {
        var localizedName = string.IsNullOrEmpty(cultureName) ? null : paymentMethod.LocalizedName?.GetValue(cultureName);
        return string.IsNullOrEmpty(localizedName) ? paymentMethod.Name : localizedName;
    }
}
