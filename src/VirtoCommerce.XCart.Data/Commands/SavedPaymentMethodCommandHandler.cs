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
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Data.Commands;

/// <summary>
/// The signed-in customer's saved-card mutations. The card rules (ownership, default card, cards in use) live in the
/// Payment module's <see cref="IStoredPaymentMethodManager"/>; this handler only maps its results to GraphQL.
/// A card that can't be added comes back as a result, because the customer may have to confirm it with the bank or wait; a
/// refused removal or default change is a GraphQL error.
/// </summary>
public class SavedPaymentMethodCommandHandler(IStoredPaymentMethodManager storedPaymentMethodManager)
    : IRequestHandler<AddSavedPaymentMethodCommand, AddSavedPaymentMethodResult>,
        IRequestHandler<RemoveSavedPaymentMethodCommand, StoredPaymentMethod>,
        IRequestHandler<SetDefaultSavedPaymentMethodCommand, StoredPaymentMethod>
{
    public const string AuthenticationRequiredCode = "AUTHENTICATION_REQUIRED";
    public const string SavedPaymentMethodErrorCode = "SAVED_PAYMENT_METHOD_ERROR";
    /// <summary>The bank declined the card: the customer checks the details or uses another card.</summary>
    public const string CardDeclinedCode = "SAVED_PAYMENT_METHOD_DECLINED";
    /// <summary>The provider refused for now; <see cref="AddSavedPaymentMethodResult.RetryAfterSeconds"/> says when trying again makes sense.</summary>
    public const string RetryLaterCode = "SAVED_PAYMENT_METHOD_RETRY_LATER";
    /// <summary>The customer already has as many saved cards as the provider allows: removing one makes room.</summary>
    public const string CardLimitReachedCode = "SAVED_PAYMENT_METHOD_LIMIT_REACHED";

    private const string DefaultErrorMessage = "The card could not be saved.";

    public virtual async Task<AddSavedPaymentMethodResult> Handle(AddSavedPaymentMethodCommand request, CancellationToken cancellationToken)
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

        return ToAddResult(await storedPaymentMethodManager.AddAsync(addRequest));
    }

    public virtual async Task<StoredPaymentMethod> Handle(RemoveSavedPaymentMethodCommand request, CancellationToken cancellationToken)
    {
        return ToResult(await storedPaymentMethodManager.RemoveAsync(request.UserId, request.Id));
    }

    public virtual async Task<StoredPaymentMethod> Handle(SetDefaultSavedPaymentMethodCommand request, CancellationToken cancellationToken)
    {
        return ToResult(await storedPaymentMethodManager.SetDefaultAsync(request.UserId, request.Id));
    }

    /// <summary>
    /// The outcome of adding a card. Where to confirm the card with the bank, and the provider's parameters for that, go out
    /// only when the bank asks for it.
    /// </summary>
    protected virtual AddSavedPaymentMethodResult ToAddResult(StoredPaymentMethodOperationResult operationResult)
    {
        var result = AbstractTypeFactory<AddSavedPaymentMethodResult>.TryCreateInstance();
        result.IsSuccess = operationResult.IsSuccess;

        if (operationResult.IsSuccess)
        {
            result.SavedPaymentMethod = operationResult.StoredPaymentMethod;
            return result;
        }

        result.ErrorCode = GetErrorCode(operationResult);
        result.ErrorMessage = operationResult.ErrorMessage ?? DefaultErrorMessage;

        if (operationResult.RetryAfter > TimeSpan.Zero)
        {
            result.RetryAfterSeconds = (int)Math.Ceiling(operationResult.RetryAfter.Value.TotalSeconds);
        }

        if (operationResult.Outcome == ChargeOutcome.RequiresAction)
        {
            result.RequiresAction = true;
            result.ActionRedirectUrl = operationResult.RecoveryUrl;
            result.PublicParameters = operationResult.PublicParameters ?? [];
        }

        return result;
    }

    protected virtual StoredPaymentMethod ToResult(StoredPaymentMethodOperationResult result)
    {
        if (result.IsSuccess)
        {
            return result.StoredPaymentMethod;
        }

        throw new ExecutionError(result.ErrorMessage ?? DefaultErrorMessage) { Code = GetErrorCode(result) };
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
