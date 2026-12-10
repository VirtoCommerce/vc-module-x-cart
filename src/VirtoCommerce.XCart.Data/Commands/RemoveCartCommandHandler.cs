using System.Threading;
using System.Threading.Tasks;
using MediatR;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Services;

namespace VirtoCommerce.XCart.Data.Commands
{
    public class RemoveCartCommandHandler : IRequestHandler<RemoveCartCommand, bool>
    {
        public RemoveCartCommandHandler(ICartAggregateRepository cartAggregateRepository)
        {
            CartAggrRepository = cartAggregateRepository;
        }

        private ICartAggregateRepository CartAggrRepository { get; set; }

        public virtual async Task<bool> Handle(RemoveCartCommand request, CancellationToken cancellationToken)
        {
            // Delete the cart the id resolves to, never the raw client string: a SQL comparison can match ids
            // (e.g. with trailing spaces) that the authorized lookup did not.
            var cart = await CartAggrRepository.GetCartByIdAsync(request.CartId, ["__none"]);
            if (cart == null)
            {
                return false;
            }

            await CartAggrRepository.RemoveCartAsync(cart.Cart.Id);

            return true;
        }
    }
}
