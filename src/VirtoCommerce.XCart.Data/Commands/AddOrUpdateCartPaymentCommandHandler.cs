using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Commands.BaseCommands;
using VirtoCommerce.XCart.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;

namespace VirtoCommerce.XCart.Data.Commands
{
    public class AddOrUpdateCartPaymentCommandHandler : CartCommandHandler<AddOrUpdateCartPaymentCommand>
    {
        private readonly ICartAvailMethodsService _cartAvailMethodService;

        public AddOrUpdateCartPaymentCommandHandler(ICartAggregateRepository cartAggregateRepository, ICartAvailMethodsService cartAvailMethodService)
            : base(cartAggregateRepository)
        {
            _cartAvailMethodService = cartAvailMethodService;
        }

        public override async Task<CartAggregate> Handle(AddOrUpdateCartPaymentCommand request, CancellationToken cancellationToken)
        {
            var cartAggregate = await GetOrCreateCartFromCommandAsync(request);

            var paymentId = request.Payment.Id?.Value ?? null;
            var existingPayment = cartAggregate.Cart.Payments.FirstOrDefault(s => paymentId != null && s.Id == paymentId);
            // The aggregate is shared through the cache: change a copy, which replaces the original only after validation.
            var payment = request.Payment.MapTo(existingPayment?.CloneTyped());
            ApplyClientAmountPolicy(request.Payment, payment, existingPayment, cartAggregate.ClientAmountPolicy);

            await cartAggregate.AddPaymentAsync(payment, await _cartAvailMethodService.GetAvailablePaymentMethodsAsync(cartAggregate));

            if (!request.Payment.DynamicProperties.IsNullOrEmpty())
            {
                await cartAggregate.UpdateCartPaymentDynamicProperties(payment, request.Payment.DynamicProperties);
            }

            cartAggregate = await SaveCartAsync(cartAggregate);
            return await GetCartById(cartAggregate.Cart.Id, request.CultureName);
        }

        /// <summary>
        /// Keeps the server-owned amounts of the payment unless the application accepts client values.
        /// </summary>
        protected virtual void ApplyClientAmountPolicy(ExpCartPayment input, Payment payment, Payment existingPayment, ClientAmountPolicy policy)
        {
            if (policy == ClientAmountPolicy.Accept)
            {
                return;
            }

            if (policy == ClientAmountPolicy.Reject)
            {
                ClientAmountPolicyExtensions.ThrowIfSpecified(input.Price, nameof(input.Price));
                ClientAmountPolicyExtensions.ThrowIfSpecified(input.Amount, nameof(input.Amount));
                ClientAmountPolicyExtensions.ThrowIfSpecified(input.Currency, nameof(input.Currency));
            }

            payment.Price = existingPayment?.Price ?? 0;
            payment.Amount = existingPayment?.Amount ?? 0;
            payment.Currency = existingPayment?.Currency;
        }
    }
}
