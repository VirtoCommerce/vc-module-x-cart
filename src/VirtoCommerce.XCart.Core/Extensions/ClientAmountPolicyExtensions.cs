using FluentValidation;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Validators;

namespace VirtoCommerce.XCart.Core.Extensions
{
    public static class ClientAmountPolicyExtensions
    {
        /// <summary>
        /// Rejects a server-owned amount field the client sent (<see cref="Models.ClientAmountPolicy.Reject"/>).
        /// </summary>
        public static void ThrowIfSpecified<T>(Optional<T> value, string fieldName)
        {
            if (value?.IsSpecified == true)
            {
                throw new ValidationException([CartErrorDescriber.ClientAmountNotAllowed(fieldName)]);
            }
        }
    }
}
