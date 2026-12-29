using System;
using System.Collections.Specialized;
using System.Threading;
using System.Threading.Tasks;
using GraphQL;
using MediatR;
using VirtoCommerce.PaymentModule.Core.Model.StoredCredentials;
using VirtoCommerce.PaymentModule.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.XCart.Core.Commands;

namespace VirtoCommerce.XCart.Data.Commands;

/// <summary>
/// The signed-in customer's saved-card mutations. The card rules (ownership, default card, cards in use) live in the
/// Payment module's <see cref="IStoredPaymentMethodManager"/>; this handler only maps its results to GraphQL errors.
/// </summary>
public class SavedPaymentMethodCommandHandler(IStoredPaymentMethodManager storedPaymentMethodManager)
    : IRequestHandler<AddSavedPaymentMethodCommand, StoredPaymentMethod>,
        IRequestHandler<RemoveSavedPaymentMethodCommand, StoredPaymentMethod>,
        IRequestHandler<SetDefaultSavedPaymentMethodCommand, StoredPaymentMethod>
{
    public const string AuthenticationRequiredCode = "AUTHENTICATION_REQUIRED";
    public const string SavedPaymentMethodErrorCode = "SAVED_PAYMENT_METHOD_ERROR";
    /// <summary>The bank declined the card: the customer checks the details or uses another card.</summary>
    public const string CardDeclinedCode = "SAVED_PAYMENT_METHOD_DECLINED";
    /// <summary>The provider refused for now; the error's <c>retryAfterSeconds</c> says when trying again makes sense.</summary>
    public const string RetryLaterCode = "SAVED_PAYMENT_METHOD_RETRY_LATER";
    /// <summary>The customer already has as many saved cards as the provider allows: removing one makes room.</summary>
    public const string CardLimitReachedCode = "SAVED_PAYMENT_METHOD_LIMIT_REACHED";

    public virtual async Task<StoredPaymentMethod> Handle(AddSavedPaymentMethodCommand request, CancellationToken cancellationToken)
    {
        var parameters = new NameValueCollection();
        foreach (var parameter in request.Parameters ?? [])
        {
            parameters[parameter.Key] = parameter.Value;
        }

        var addRequest = AbstractTypeFactory<AddStoredPaymentMethodRequest>.TryCreateInstance();
        addRequest.StoreId = request.StoreId;
        addRequest.CustomerId = request.UserId;
        addRequest.OrganizationId = request.OrganizationId;
        addRequest.PaymentMethodCode = request.PaymentMethodCode;
        addRequest.Parameters = parameters;
        addRequest.SetDefault = request.SetDefault == true;

        return ToResult(await storedPaymentMethodManager.AddAsync(addRequest));
    }

    public virtual async Task<StoredPaymentMethod> Handle(RemoveSavedPaymentMethodCommand request, CancellationToken cancellationToken)
    {
        return ToResult(await storedPaymentMethodManager.RemoveAsync(request.UserId, request.Id));
    }

    public virtual async Task<StoredPaymentMethod> Handle(SetDefaultSavedPaymentMethodCommand request, CancellationToken cancellationToken)
    {
        return ToResult(await storedPaymentMethodManager.SetDefaultAsync(request.UserId, request.Id));
    }

    protected virtual StoredPaymentMethod ToResult(StoredPaymentMethodOperationResult result)
    {
        if (result.IsSuccess)
        {
            return result.StoredPaymentMethod;
        }

        var error = new ExecutionError(result.ErrorMessage ?? "The card could not be saved.") { Code = GetErrorCode(result) };
        if (result.RetryAfter > TimeSpan.Zero)
        {
            error.Data["retryAfterSeconds"] = (int)Math.Ceiling(result.RetryAfter.Value.TotalSeconds);
        }

        // The bank must confirm the card first: where the customer confirms it, or what the provider's in-page step needs.
        if (result.Outcome == ChargeOutcome.RequiresAction)
        {
            if (!string.IsNullOrEmpty(result.RecoveryUrl))
            {
                error.Data["recoveryUrl"] = result.RecoveryUrl;
            }

            if (result.PublicParameters?.Count > 0)
            {
                error.Data["publicParameters"] = result.PublicParameters;
            }
        }

        throw error;
    }

    /// <summary>A code per kind of failure, so the storefront can show its own translated text for it.</summary>
    protected virtual string GetErrorCode(StoredPaymentMethodOperationResult result)
    {
        if (result.IsCardLimitReached)
        {
            return CardLimitReachedCode;
        }

        if (result.RetryAfter > TimeSpan.Zero)
        {
            return RetryLaterCode;
        }

        return result.Outcome switch
        {
            ChargeOutcome.RequiresAction => AuthenticationRequiredCode,
            ChargeOutcome.HardDecline or ChargeOutcome.SoftDecline => CardDeclinedCode,
            _ => SavedPaymentMethodErrorCode,
        };
    }
}
