using System.Linq;
using FluentValidation;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model.Configuration;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.CatalogModule.Core.ModuleConstants;

namespace VirtoCommerce.XCart.Core.Validators;

public class CartValidator : AbstractValidator<CartValidationContext>, ICartValidator<CartValidationContext>
{
    public int Order => ModuleConstants.ValidationOrder.Core;

    protected virtual CartLineItemValidator LineItemValidator { get; set; }
    protected virtual CartShipmentValidator ShipmentValidator { get; set; }
    protected virtual CartPaymentValidator PaymentValidator { get; set; }

    public CartValidator()
    {
        LineItemValidator = AbstractTypeFactory<CartLineItemValidator>.TryCreateInstance();
        ShipmentValidator = AbstractTypeFactory<CartShipmentValidator>.TryCreateInstance();
        PaymentValidator = AbstractTypeFactory<CartPaymentValidator>.TryCreateInstance();

        RuleFor(x => x.CartAggregate.Cart).NotNull();
        RuleFor(x => x.CartAggregate.Cart.Name).NotEmpty();
        RuleFor(x => x.CartAggregate.Cart.Currency).NotEmpty();
        RuleFor(x => x.CartAggregate.Cart.CustomerId).NotEmpty();

        RuleSet(ModuleConstants.ValidationRuleSets.Items, () =>
            RuleFor(x => x).Custom((cartContext, context) =>
            {
                ApplyRuleForItems(cartContext, context);
            }));

        RuleSet(ModuleConstants.ValidationRuleSets.Shipments, () =>
            RuleFor(x => x).Custom((cartContext, context) =>
            {
                ApplyRuleForShipments(cartContext, context);
            }));

        RuleSet(ModuleConstants.ValidationRuleSets.Payments, () =>
            RuleFor(x => x).Custom((cartContext, context) =>
            {
                ApplyRuleForPayments(cartContext, context);
            }));

        RuleSet(ModuleConstants.ValidationRuleSets.OrderCreate, () =>
            RuleFor(x => x).Custom((cartContext, context) =>
            {
                ApplyRuleForOrderCreate(cartContext, context);
            }));
    }

    protected virtual void ApplyRuleForPayments(CartValidationContext cartContext, ValidationContext<CartValidationContext> context)
    {
        cartContext.CartAggregate.Cart.Payments?.Apply(payment =>
        {
            var paymentContext = new PaymentValidationContext
            {
                Payment = payment,
                AvailPaymentMethods = cartContext.AvailPaymentMethods,
            };
            var result = PaymentValidator.Validate(paymentContext);
            result.Errors.Apply(x => context.AddFailure(x));
        });
    }

    protected virtual void ApplyRuleForShipments(CartValidationContext cartContext, ValidationContext<CartValidationContext> context)
    {
        cartContext.CartAggregate.Cart.Shipments?.Apply(shipment =>
        {
            var shipmentContext = new ShipmentValidationContext
            {
                Shipment = shipment,
                AvailShippingRates = cartContext.AvailShippingRates,
            };
            var result = ShipmentValidator.Validate(shipmentContext);
            result.Errors.Apply(x => context.AddFailure(x));
        });
    }

    protected virtual void ApplyRuleForItems(CartValidationContext cartContext, ValidationContext<CartValidationContext> context)
    {
        cartContext.CartAggregate.SelectedLineItems.Apply(item =>
        {
            var lineItemContext = new LineItemValidationContext
            {
                LineItem = item,
                AllCartProducts = cartContext.AllCartProducts ?? cartContext.CartAggregate.CartProducts.Values,
            };
            var result = LineItemValidator.Validate(lineItemContext);
            result.Errors.Apply(x => context.AddFailure(x));
        });
    }

    protected virtual void ApplyRuleForOrderCreate(CartValidationContext cartContext, ValidationContext<CartValidationContext> context)
    {
        // don't use RuleFor here
        if (!cartContext.CartAggregate.SelectedLineItems.Any())
        {
            context.AddFailure(CartErrorDescriber.AllLineItemsUnselected(cartContext.CartAggregate.Cart));
        }

        ValidateConfiguredLineItems(cartContext, context);
    }

    /// <summary>
    /// Re-checks the stored configuration against the product configuration: items can reach the cart from a
    /// wishlist or the saved-for-later list, where configuration errors are not enforced.
    /// </summary>
    protected virtual void ValidateConfigurationItems(LineItem lineItem, ProductConfiguration configuration, ValidationContext<CartValidationContext> context)
    {
        var sections = configuration.Sections.ToDictionary(x => x.Id);

        foreach (var configurationItem in lineItem.ConfigurationItems?.Where(x => x.SelectedForCheckout) ?? [])
        {
            if (!sections.TryGetValue(configurationItem.SectionId ?? string.Empty, out var section) || section.Type != configurationItem.Type)
            {
                context.AddFailure(CartErrorDescriber.ConfigurationSectionNotFound(lineItem, configurationItem.SectionId));
                continue;
            }

            switch (section.Type)
            {
                case ConfigurationSectionTypeProduct or ConfigurationSectionTypeVariation when configurationItem.Quantity <= 0:
                    context.AddFailure(CartErrorDescriber.ProductMinQuantityError(lineItem, configurationItem.Quantity, ModuleConstants.LineItemMinQuantity));
                    break;
                case ConfigurationSectionTypeProduct when section.Options.Count > 0 && section.Options.All(x => x.ProductId != configurationItem.ProductId):
                    context.AddFailure(CartErrorDescriber.ProductUnavailableForSectionError(nameof(LineItem), configurationItem.ProductId, section.Id));
                    break;
                case ConfigurationSectionTypeText when !IsTextAllowed(section, configurationItem.CustomText):
                    context.AddFailure(CartErrorDescriber.CustomTextMaxLengthExceeded(lineItem, section.MaxLength ?? 0));
                    break;
            }
        }
    }

    private static bool IsTextAllowed(ProductConfigurationSection section, string customText)
    {
        if (string.IsNullOrEmpty(customText) || !section.MaxLength.HasValue || customText.Length <= section.MaxLength.Value)
        {
            return true;
        }

        return section.AllowPredefinedOptions && section.Options.Any(x => string.Equals(x.Text, customText, System.StringComparison.Ordinal));
    }

    protected virtual void ValidateConfiguredLineItems(CartValidationContext cartContext, ValidationContext<CartValidationContext> context)
    {
        if (cartContext.ProductConfigurations.IsNullOrEmpty())
        {
            return;
        }

        foreach (var lineItem in cartContext.CartAggregate.SelectedLineItems.Where(x => x.IsConfigured))
        {
            if (!cartContext.ProductConfigurations.TryGetValue(lineItem.ProductId, out var configuration)
                || configuration.Sections.IsNullOrEmpty())
            {
                continue;
            }

            var selectedSectionIds = lineItem.ConfigurationItems?
                .Where(x => x.SelectedForCheckout)
                .Select(x => x.SectionId)
                .ToHashSet() ?? [];

            var missingRequiredSectionIds = configuration.Sections
                .Where(x => x.IsRequired)
                .Where(x => string.IsNullOrEmpty(x.DependsOnSectionId) || selectedSectionIds.Contains(x.DependsOnSectionId))
                .Select(x => x.Id)
                .Where(x => !selectedSectionIds.Contains(x))
                .ToList();

            if (missingRequiredSectionIds.Count > 0)
            {
                context.AddFailure(CartErrorDescriber.MissingRequiredSections(lineItem, missingRequiredSectionIds));
            }

            ValidateConfigurationItems(lineItem, configuration, context);
        }
    }
}
