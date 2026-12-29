using System.Collections.Generic;
using VirtoCommerce.PaymentModule.Core.Model.StoredCredentials;

namespace VirtoCommerce.XCart.Core.Models;

/// <summary>
/// The outcome of adding a card: the saved card, or why it isn't saved and what the customer can do about it.
/// </summary>
public class AddSavedPaymentMethodResult
{
    public bool IsSuccess { get; set; }

    /// <summary>A code per kind of failure, so the storefront can show its own translated text for it.</summary>
    public string ErrorCode { get; set; }

    public string ErrorMessage { get; set; }

    /// <summary>When the provider refused for now: in how many seconds trying again makes sense.</summary>
    public int? RetryAfterSeconds { get; set; }

    /// <summary>
    /// True when the customer must confirm the card with the bank (3-D Secure) before it is saved: at
    /// <see cref="ActionRedirectUrl"/>, or in the page with the provider's <see cref="PublicParameters"/>.
    /// </summary>
    public bool RequiresAction { get; set; }

    public string ActionRedirectUrl { get; set; }

    public Dictionary<string, string> PublicParameters { get; set; } = [];

    /// <summary>The saved card. Empty when the card isn't saved.</summary>
    public StoredPaymentMethod SavedPaymentMethod { get; set; }
}
