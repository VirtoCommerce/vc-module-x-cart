using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoFixture;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model.Configuration;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Core.Validators;
using VirtoCommerce.XCart.Data.Commands;
using VirtoCommerce.XCart.Tests.Helpers;
using Xunit;
using ProductConfigurationSection = VirtoCommerce.CatalogModule.Core.Model.Configuration.ProductConfigurationSection;

namespace VirtoCommerce.XCart.Tests.Validators
{
    /// <summary>
    /// Line quantities stay positive and configurations stay within the product configuration on every path into an order (VCST-7207).
    /// </summary>
    public class QuantitySecurityTests : XCartMoqHelper
    {
        // XCART-15, XCART-14: wishlist adds ignore validation errors, but not the quantity bounds.
        [Theory]
        [InlineData(-5)]
        [InlineData(0)]
        [InlineData(ModuleConstants.LineItemQualityLimit + 1)]
        public async Task AddItem_IgnoringValidationErrors_QuantityOutOfBounds_IsNotAdded(int quantity)
        {
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.Cart.Items = [];
            var newCartItem = BuildNewCartItem("product", quantity, 90m);
            newCartItem.IgnoreValidationErrors = true;

            var lineItem = await cartAggregate.AddItemAndReturnAsync(newCartItem);

            lineItem.Should().BeNull();
            cartAggregate.Cart.Items.Should().BeEmpty();
        }

        // XCART-04
        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public async Task AddConfiguredItem_NonPositiveQuantity_IsNotAdded(int quantity)
        {
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.Cart.Items = [];
            var newCartItem = BuildNewCartItem("configurable", quantity, 950m);

            var lineItem = await cartAggregate.AddConfiguredItemAndReturnAsync(newCartItem, new LineItem { ProductId = "configurable", IsConfigured = true });

            lineItem.Should().BeNull();
            cartAggregate.Cart.Items.Should().BeEmpty();
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "PRODUCT_MIN_QTY");
        }

        // XCART-08
        [Theory]
        [InlineData(-5)]
        [InlineData(0)]
        public void CheckoutLineValidator_NonPositiveQuantity_IsInvalid(int quantity)
        {
            var product = new CartProduct(new CatalogProduct { Id = "product", IsActive = true, IsBuyable = true, TrackInventory = false });
            product.ApplyPrices([new PricingModule.Core.Model.Price { ProductId = "product", Currency = CURRENCY_CODE, List = 10m }], GetCurrency());

            var result = new CartLineItemValidator().Validate(new LineItemValidationContext
            {
                LineItem = new LineItem { ProductId = "product", Quantity = quantity, Currency = CURRENCY_CODE },
                AllCartProducts = [product],
            });

            result.Errors.Should().ContainSingle(x => x.ErrorCode == "PRODUCT_MIN_QTY");
        }

        // XCART-05
        [Fact]
        public async Task ChangeItemQuantity_ReadOnlyLine_KeepsQuantity()
        {
            var (cartAggregate, lineItem, cartProduct) = CreateCart(isReadOnly: true);

            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment { LineItem = lineItem, LineItemId = lineItem.Id, NewQuantity = 50, CartProduct = cartProduct });

            lineItem.Quantity.Should().Be(2);
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_IS_READ_ONLY");
        }

        [Fact]
        public async Task ChangeItemQuantity_NegativeQuantity_KeepsQuantity()
        {
            var (cartAggregate, lineItem, cartProduct) = CreateCart(isReadOnly: false);

            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment { LineItem = lineItem, LineItemId = lineItem.Id, NewQuantity = -3, CartProduct = cartProduct });

            lineItem.Quantity.Should().Be(2);
        }

        // Wishlists validate quantity changes with the default rule set only; the line limit still holds.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ChangeItemQuantity_AboveLineLimit_KeepsQuantity(bool isWishlist)
        {
            var (cartAggregate, lineItem, cartProduct) = CreateCart(isReadOnly: false);
            if (isWishlist)
            {
                cartAggregate.ValidationRuleSet = ["default"];
            }

            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment { LineItem = lineItem, LineItemId = lineItem.Id, NewQuantity = ModuleConstants.LineItemQualityLimit + 1, CartProduct = cartProduct });

            lineItem.Quantity.Should().Be(2);
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_LIMIT");
        }

        [Fact]
        public async Task ChangeItemQuantity_AtLineLimit_IsApplied()
        {
            var (cartAggregate, lineItem, cartProduct) = CreateCart(isReadOnly: false);
            cartAggregate.ValidationRuleSet = ["default"];

            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment { LineItem = lineItem, LineItemId = lineItem.Id, NewQuantity = ModuleConstants.LineItemQualityLimit, CartProduct = cartProduct });

            lineItem.Quantity.Should().Be(ModuleConstants.LineItemQualityLimit);
        }

        // Adding a product that is already on the list adds to its quantity: the sum stays within the line limit.
        [Fact]
        public async Task AddItem_IgnoringValidationErrors_MergedQuantityAboveLineLimit_KeepsQuantity()
        {
            var cartAggregate = GetValidCartAggregate();
            var newCartItem = BuildNewCartItem("product", 1, 90m);
            newCartItem.IgnoreValidationErrors = true;
            _mapperMock
                .Setup(m => m.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cp, _) => new LineItem { ProductId = cp.Id });
            var existing = new LineItem { Id = "line-1", ProductId = newCartItem.CartProduct.Id, Quantity = ModuleConstants.LineItemQualityLimit, Currency = CURRENCY_CODE };
            cartAggregate.Cart.Items = [existing];

            await cartAggregate.AddItemAndReturnAsync(newCartItem);

            cartAggregate.Cart.Items.Should().ContainSingle();
            existing.Quantity.Should().Be(ModuleConstants.LineItemQualityLimit);
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_LIMIT");
        }

        [Theory]
        [InlineData(-2)]
        [InlineData(0)]
        public async Task ChangeConfiguredItem_NonPositiveQuantity_IsRefused(int quantity)
        {
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem { Id = "line-1", ProductId = "configurable", IsConfigured = true, Quantity = 1, ConfigurationItems = [] };
            cartAggregate.Cart.Items = [lineItem];

            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(cartAggregate);
            var mediator = new Mock<IMediator>();

            var handler = new ChangeCartConfiguredLineItemCommandHandler(repository.Object, mediator.Object);
            var act = () => handler.Handle(new ChangeCartConfiguredLineItemCommand { CartId = cartAggregate.Cart.Id, LineItemId = "line-1", Quantity = quantity }, CancellationToken.None);

            await act.Should().ThrowAsync<ValidationException>();
            lineItem.Quantity.Should().Be(1);
            mediator.Verify(x => x.Send(It.IsAny<CreateConfiguredLineItemCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        }

        // XCART-03: configured items may reach the cart from a list where configuration errors are not enforced.
        [Fact]
        public async Task OrderCreate_ProductOutsideTheSectionOptions_IsInvalid()
        {
            var result = await ValidateOrderCreateAsync(new ConfigurationItem { SectionId = "product-section", Type = "Product", ProductId = "cheap", Quantity = 1, SelectedForCheckout = true });

            result.Errors.Should().Contain(x => x.ErrorCode == "CONFIGURATION_SECTION_PRODUCT_UNAVAILABLE");
        }

        [Fact]
        public async Task OrderCreate_NegativeSectionQuantity_IsInvalid()
        {
            var result = await ValidateOrderCreateAsync(new ConfigurationItem { SectionId = "product-section", Type = "Product", ProductId = "option", Quantity = -5, SelectedForCheckout = true });

            result.Errors.Should().Contain(x => x.ErrorCode == "PRODUCT_MIN_QTY");
        }

        [Fact]
        public async Task OrderCreate_TextLongerThanMaxLength_IsInvalid()
        {
            var result = await ValidateOrderCreateAsync(new ConfigurationItem { SectionId = "text-section", Type = "Text", CustomText = new string('x', 11), SelectedForCheckout = true });

            result.Errors.Should().Contain(x => x.ErrorCode == "CONFIGURATION_SECTION_CUSTOM_TEXT_MAX_LENGTH_EXCEEDED");
        }

        [Fact]
        public async Task OrderCreate_UnknownSection_IsInvalid()
        {
            var result = await ValidateOrderCreateAsync(new ConfigurationItem { SectionId = "other", Type = "Text", CustomText = "x", SelectedForCheckout = true });

            result.Errors.Should().Contain(x => x.ErrorCode == "CONFIGURATION_SECTION_NOT_FOUND");
        }

        [Fact]
        public async Task OrderCreate_ValidConfiguration_IsValid()
        {
            var result = await ValidateOrderCreateAsync(
                new ConfigurationItem { SectionId = "product-section", Type = "Product", ProductId = "option", Quantity = 2, SelectedForCheckout = true },
                new ConfigurationItem { SectionId = "text-section", Type = "Text", CustomText = "short", SelectedForCheckout = true });

            result.IsValid.Should().BeTrue();
        }

        private async Task<FluentValidation.Results.ValidationResult> ValidateOrderCreateAsync(params ConfigurationItem[] configurationItems)
        {
            var lineItem = new LineItem { ProductId = "configurable", SelectedForCheckout = true, IsConfigured = true, Quantity = 1, ConfigurationItems = configurationItems };
            var cart = GetCart();
            cart.Items = [lineItem];

            var configuration = new ProductConfiguration
            {
                Sections =
                [
                    new ProductConfigurationSection { Id = "product-section", Type = "Product", Options = [new ProductConfigurationOption { ProductId = "option" }] },
                    new ProductConfigurationSection { Id = "text-section", Type = "Text", MaxLength = 10 },
                ],
            };

            var context = new CartValidationContext
            {
                CartAggregate = GetValidCartAggregate(cart),
                ProductConfigurations = new Dictionary<string, ProductConfiguration> { ["configurable"] = configuration },
            };

            return await new CartValidator().ValidateAsync(context, options => options.IncludeRuleSets("orderCreate"), TestContext.Current.CancellationToken);
        }

        private (CartAggregate, LineItem, CartProduct) CreateCart(bool isReadOnly)
        {
            var cartAggregate = GetValidCartAggregate();

            var product = _fixture.Create<CatalogProduct>();
            product.PackSize = 1;
            product.MinQuantity = null;
            product.MaxQuantity = null;
            product.TrackInventory = false;

            var lineItem = _fixture.Create<LineItem>();
            lineItem.ProductId = product.Id;
            lineItem.Quantity = 2;
            lineItem.IsReadOnly = isReadOnly;
            lineItem.IsGift = false;
            lineItem.IsConfigured = false;
            cartAggregate.Cart.Items = [lineItem];

            return (cartAggregate, lineItem, new CartProduct(product));
        }
    }
}
