using FluentValidation;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Specifications;

namespace VirtoCommerce.XCart.Core.Validators
{
    public class ItemQtyAdjustmentValidator : AbstractValidator<ItemQtyAdjustment>, ICartValidator<ItemQtyAdjustment>
    {
        public int Order => ModuleConstants.ValidationOrder.Core;

        public ItemQtyAdjustmentValidator()
        {
            RuleFor(x => x.NewQuantity).GreaterThan(0);
            RuleFor(x => x.LineItemId).NotNull();
            RuleFor(x => x.CartProduct).NotNull();

            // The line limit holds in every rule set, wishlists included.
            RuleFor(x => x).Custom((qtyAdjust, context) =>
            {
                if (qtyAdjust.NewQuantity > ModuleConstants.LineItemQualityLimit)
                {
                    context.AddFailure(CartErrorDescriber.ProductQuantityLimitError((IEntity)qtyAdjust.LineItem ?? new LineItem { Id = qtyAdjust.LineItemId }, ModuleConstants.LineItemQualityLimit));
                }
            });

            RuleSet(ModuleConstants.ValidationRuleSets.Strict, () =>
            {
                RuleFor(x => x).Custom((qtyAdjust, context) =>
                {
                    if (qtyAdjust.LineItem == null)
                    {
                        context.AddFailure(CartErrorDescriber.LineItemWithGivenIdNotFound(new LineItem { Id = qtyAdjust.LineItemId }));
                    }
                    else if (qtyAdjust.LineItem.IsReadOnly || qtyAdjust.LineItem.IsGift)
                    {
                        context.AddFailure(CartErrorDescriber.LineItemIsReadOnly(qtyAdjust.LineItem));
                    }

                    if (qtyAdjust.CartProduct != null && !new ProductIsAvailableSpecification().IsSatisfiedBy(qtyAdjust.CartProduct, qtyAdjust.NewQuantity))
                    {
                        context.AddFailure(CartErrorDescriber.ProductQtyInsufficientError(qtyAdjust.CartProduct, qtyAdjust.NewQuantity, qtyAdjust.CartProduct.AvailableQuantity));
                    }

                    if (qtyAdjust.CartProduct?.Product != null && !AbstractTypeFactory<PackSizeLimitSpecification>.TryCreateInstance().IsSatisfiedBy(qtyAdjust.CartProduct, qtyAdjust.NewQuantity))
                    {
                        context.AddFailure(CartErrorDescriber.ProductPackSizeError((IEntity)qtyAdjust.LineItem ?? qtyAdjust.CartProduct.Product, qtyAdjust.NewQuantity, qtyAdjust.CartProduct.Product.PackSize));
                    }

                    var minQuantity = qtyAdjust.CartProduct?.Product?.MinQuantity;
                    if (qtyAdjust.NewQuantity < minQuantity)
                    {
                        context.AddFailure(CartErrorDescriber.ProductMinQuantityError(qtyAdjust.CartProduct, qtyAdjust.NewQuantity, minQuantity.Value));
                    }

                    var maxQuantity = qtyAdjust.CartProduct?.Product?.MaxQuantity;
                    if (maxQuantity > 0 && qtyAdjust.NewQuantity > maxQuantity)
                    {
                        context.AddFailure(CartErrorDescriber.ProductMaxQuantityError(qtyAdjust.CartProduct, qtyAdjust.NewQuantity, maxQuantity.Value));
                    }
                });
            });
        }
    }
}
