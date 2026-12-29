using System.Linq;
using GraphQL;
using GraphQL.Types;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Schemas;
using VirtoCommerce.XCart.Core.Models;

namespace VirtoCommerce.XCart.Core.Schemas;

public class AddSavedPaymentMethodResultType : ExtendableGraphType<AddSavedPaymentMethodResult>
{
    public AddSavedPaymentMethodResultType()
    {
        Name = "AddSavedPaymentMethodResult";
        Description = "The outcome of adding a card: the saved card, or why it isn't saved and what the customer can do about it.";

        Field(x => x.IsSuccess);
        Field(x => x.ErrorCode, nullable: true).Description("A code per kind of failure, to show a translated text for it.");
        Field(x => x.ErrorMessage, nullable: true);
        Field(x => x.RetryAfterSeconds, nullable: true).Description("In how many seconds trying again makes sense, when the provider refused for now.");
        Field(x => x.RequiresAction).Description("True when the customer must confirm the card with the bank (3-D Secure) before it is saved.");
        Field(x => x.ActionRedirectUrl, nullable: true).Description("Where the customer confirms the card, when the provider confirms it on its own page.");
        Field<ListGraphType<KeyValueType>>(nameof(AddSavedPaymentMethodResult.PublicParameters).ToCamelCase())
            .Description("What the storefront needs to show the provider's confirmation step in the page.")
            .Resolve(context => context.Source.PublicParameters?.Select(x => new KeyValue { Key = x.Key, Value = x.Value }));
        Field<SavedPaymentMethodType>(nameof(AddSavedPaymentMethodResult.SavedPaymentMethod).ToCamelCase())
            .Description("The saved card. Empty when the card isn't saved.")
            .Resolve(context => context.Source.SavedPaymentMethod);
    }
}
