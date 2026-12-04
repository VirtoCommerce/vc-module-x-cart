using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Commands.BaseCommands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;

namespace VirtoCommerce.XCart.Data.Commands
{
    public class UpdateWishlistItemsCommandHandler : CartCommandHandler<UpdateWishlistItemsCommand>
    {
        private readonly ICartProductService _cartProductService;

        public UpdateWishlistItemsCommandHandler(ICartAggregateRepository cartAggregateRepository, ICartProductService cartProductService)
            : base(cartAggregateRepository)
        {
            _cartProductService = cartProductService;
        }

        public override async Task<CartAggregate> Handle(UpdateWishlistItemsCommand request, CancellationToken cancellationToken)
        {
            var cartAggregate = await CartRepository.GetCartByIdAsync(request.ListId);

            cartAggregate.ValidationRuleSet = ["default"];

            // One entry per line item (the last one wins), matched to the lines of the list.
            var lineItemsById = cartAggregate.Cart.Items
                .Where(x => x.Id != null)
                .GroupBy(x => x.Id)
                .ToDictionary(x => x.Key, x => x.First());

            var changes = (request.Items ?? [])
                .Where(x => x.LineItemId != null && lineItemsById.ContainsKey(x.LineItemId))
                .GroupBy(x => x.LineItemId)
                .Select(x => (Item: x.Last(), LineItem: lineItemsById[x.Key]))
                .ToList();

            foreach (var (item, _) in changes.Where(x => x.Item.Quantity <= 0))
            {
                await cartAggregate.RemoveItemAsync(item.LineItemId);
            }

            var quantityChanges = changes.Where(x => x.Item.Quantity > 0).ToList();
            if (quantityChanges.Count > 0)
            {
                // Products of all changed lines are loaded at once, not once per requested entry.
                var productPairs = quantityChanges
                    .Select(x => (x.LineItem.Currency, x.LineItem.ProductId))
                    .Distinct()
                    .ToList();
                var products = await _cartProductService.GetCartProductsAsync(cartAggregate, productPairs);

                foreach (var (item, lineItem) in quantityChanges)
                {
                    var productKey = cartAggregate.GetCartProductKey(lineItem);
                    CartProduct product = null;
                    if (productKey != null && products != null)
                    {
                        products.TryGetValue(productKey, out product);
                    }

                    await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment
                    {
                        LineItem = lineItem,
                        LineItemId = item.LineItemId,
                        NewQuantity = item.Quantity,
                        CartProduct = product
                    });
                }
            }

            return await SaveCartAsync(cartAggregate);
        }
    }
}
