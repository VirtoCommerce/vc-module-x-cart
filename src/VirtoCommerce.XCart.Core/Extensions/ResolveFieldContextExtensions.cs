using System.Linq;
using GraphQL;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using static VirtoCommerce.XCart.Core.ModuleConstants;

namespace VirtoCommerce.XCart.Core.Extensions
{
    public static class ResolveFieldContextExtensions
    {
        public static CartAggregate GetCart(this IResolveFieldContext userContext)
        {
            return userContext.GetValueForSource<CartAggregate>();
        }

        public static Currency CartCurrency(this IResolveFieldContext userContext)
        {
            return userContext.GetValueForSource<CartAggregate>().Currency;
        }

        /// <summary>
        /// Returns the currency that matches the line item's <see cref="LineItem.Currency"/> code,
        /// looked up in the cart's <see cref="CartAggregate.AllCurrencies"/>.
        /// Falls back to <see cref="CartAggregate.Currency"/> if LineItem.Currency is null or empty.
        /// </summary>
        public static Currency GetLineItemCurrency(this IResolveFieldContext<LineItem> context)
        {
            var cart = context.GetCart();
            if (cart == null)
            {
                return null;
            }

            if (context.Source.Currency.IsNullOrEmpty())
            {
                return cart.Currency;
            }

            return cart.AllCurrencies?.FirstOrDefault(x => x.Code.EqualsIgnoreCase(context.Source.Currency));
        }

        public static Currency GetConfiguratonItemCurrency(this IResolveFieldContext<ConfigurationItem> context)
        {
            var cart = context.GetCart();
            if (cart == null)
            {
                return null;
            }

            var lineItem = cart.Cart?.Items?.FirstOrDefault(x => x.Id == context.Source.LineItemId);
            if (lineItem == null || lineItem.Currency.IsNullOrEmpty())
            {
                return cart.Currency;
            }

            return cart.AllCurrencies?.FirstOrDefault(x => x.Code.EqualsIgnoreCase(lineItem.Currency)) ?? cart.Currency;
        }

        public static Money GetTotal(this IResolveFieldContext<CartAggregate> context, decimal number)
        {
            return context.Source.HasSelectedLineItems
                ? number.ToMoney(context.Source.Currency)
                : new Money(0.0m, context.Source.Currency);
        }

        public static Money GetTotal(this IResolveFieldContext<CartTotalAggregate> context, decimal number)
        {
            var total = context.Source;

            if (!total.IsDefaultTotalCurrency)
            {
                return number.ToMoney(context.Source.Currency);
            }

            return (total.CartAggregate?.HasSelectedLineItems ?? false)
                ? number.ToMoney(context.Source.Currency)
                : new Money(0.0m, context.Source.Currency);
        }

        public static T GetCartCommand<T>(this IResolveFieldContext context)
            where T : ICartRequest
        {
            var cartCommand = (T)context.GetArgument(GenericTypeHelper.GetActualType<T>(), SchemaConstants.CommandName)
                ?? throw new ExecutionError($"The '{SchemaConstants.CommandName}' argument is required.") { Code = Constants.ValidationErrorCode };

            cartCommand.OrganizationId = context.GetCurrentOrganizationId();
            // An empty user id would match the carts of every customer in a search, so it means no user.
            cartCommand.UserId = NormalizeUserId(cartCommand.UserId);

            return cartCommand;
        }

        public static T GetCartQuery<T>(this IResolveFieldContext context) where T : ICartQuery
        {
            var result = AbstractTypeFactory<T>.TryCreateInstance();
            result.StoreId = context.GetArgumentOrValue<string>("storeId");
            result.UserId = NormalizeUserId(context.GetArgumentOrValue<string>("userId"));
            result.OrganizationId = context.GetCurrentOrganizationId();
            result.CurrencyCode = context.GetArgumentOrValue<string>("currencyCode");
            result.CultureName = context.GetArgumentOrValue<string>("cultureName");
            result.CartType = context.GetArgumentOrValue<string>("cartType");
            result.CartName = context.GetArgumentOrValue<string>("cartName");

            return result;
        }

        private static string NormalizeUserId(string userId)
        {
            return string.IsNullOrWhiteSpace(userId) ? null : userId;
        }
    }
}
