using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoFixture;
using FluentAssertions;
using FluentValidation.Results;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.FileExperienceApi.Core.Models;
using VirtoCommerce.MarketingModule.Core.Model.Promotions;
using VirtoCommerce.PaymentModule.Core.Model;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.ShippingModule.Core.Model;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Core.Validators;
using VirtoCommerce.XCart.Tests.Helpers;
using VirtoCommerce.XCart.Tests.Helpers.Stubs;
using Xunit;
using Address = VirtoCommerce.CartModule.Core.Model.Address;
using AddressType = VirtoCommerce.CoreModule.Core.Common.AddressType;

namespace VirtoCommerce.XCart.Tests.Aggregates
{
    public class CartAggregateTests : XCartMoqHelper
    {
        private readonly CartAggregate _aggregate;

        public CartAggregateTests()
        {
            _aggregate = new CartAggregate(
                _marketingPromoEvaluatorMock.Object,
                _shoppingCartTotalsCalculatorMock.Object,
                _taxProviderSearchServiceMock.Object,
                _cartProductServiceMock.Object,
                _dynamicPropertyUpdaterService.Object,
                _mapperMock.Object,
                _memberService.Object,
                _genericPipelineLauncherMock.Object,
                _fileUploadService.Object,
                _cartValidationContextFactoryMock.Object,
                _cartItemBuilder,
                _cartValidatorRegistry);

            var cart = GetCart();
            var member = GetMember();
            var store = GetStore();
            var currency = GetCurrency();

            _aggregate.GrabCart(cart, store, member, currency);

            _aggregate.RecalculateAsync().GetAwaiter().GetResult();
        }

        #region UpdateCartComment

        [Fact]
        public async Task UpdateCartComment_ShouldSaveCommentToAggregate()
        {
            // Arrange
            var comment = _fixture.Create<string>();

            // Act
            await _aggregate.UpdateCartComment(comment);

            // Assert
            _aggregate.Cart.Should().NotBeNull();
            _aggregate.Cart.Comment.Should().Be(comment);
        }

        #endregion UpdateCartComment

        #region AddItemAsync

        [Fact]
        public async Task AddItemAsync_ShouldThrowArgumentNullException_IfNewCartItemIsNull()
        {
            // Arrange
            NewCartItem newCartItem = null;

            // Act
            var action = async () => await _aggregate.AddItemAsync(newCartItem);

            // Assert
            await action.Should().ThrowExactlyAsync<ArgumentNullException>("NewCartItem is null");
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public async Task AddItemAsync_ShouldThrow_IfQuantityLessOrEqualZero(int quantity)
        {
            // Arrange
            var productId = _fixture.Create<string>();
            var newCartItem = new NewCartItem(productId, quantity);

            var shoppingCart = _fixture.Create<ShoppingCart>();
            shoppingCart.Items = Enumerable.Empty<LineItem>().ToList();

            // Act
            var aggregateAfterAddItem = await _aggregate.AddItemAsync(newCartItem);

            // Assert
            aggregateAfterAddItem.OperationValidationErrors.Should().NotBeEmpty();
            aggregateAfterAddItem.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "GreaterThanValidator");
            aggregateAfterAddItem.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "NotNullValidator");
        }

        [Fact]
        public async Task AddItemAsync_BuildsCartMappingContext_FromCartAndNewCartItem()
        {
            // Arrange
            CartMappingContext capturedContext = null;
            _mapperMock
                .Setup(m => m.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cartProduct, context) =>
                {
                    capturedContext = context;
                    return new LineItem { ProductId = cartProduct.Id };
                });

            var product = new CartProduct(new CatalogProduct { Id = "prod-1", IsActive = true, IsBuyable = true });
            var newCartItem = new NewCartItem("prod-1", 1) { CartProduct = product, ItemCurrencyCode = "EUR" };

            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ValidationRuleSet = ["default"];
            cartAggregate.Cart.Items = new List<LineItem>();
            cartAggregate.Cart.LanguageCode = CULTURE_NAME;

            // Act
            await cartAggregate.AddItemAsync(newCartItem);

            // Assert
            capturedContext.Should().NotBeNull();
            capturedContext.CultureName.Should().Be(CULTURE_NAME);
            capturedContext.CurrencyCode.Should().Be("EUR");
            capturedContext.NewCartItem.Should().BeSameAs(newCartItem);
        }

        #endregion AddItemAsync

        #region AddItemsAsync

        [Fact]
        public async Task AddItemsAsync_ItemsExist_ShouldAddNewItems()
        {
            // Arrange
            var productId1 = _fixture.Create<string>();
            var newCartItem1 = new NewCartItem(productId1, 1);

            var productId2 = _fixture.Create<string>();
            var newCartItem2 = new NewCartItem(productId2, 2);

            var newCartItems = new List<NewCartItem> { newCartItem1, newCartItem2 };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    var cartProduct1 = new CartProduct(new CatalogProduct { Id = productId1, IsActive = true, IsBuyable = true });
                    var cartProduct2 = new CartProduct(new CatalogProduct { Id = productId2, IsActive = true, IsBuyable = true });

                    return new Dictionary<string, CartProduct>
                    {
                        { CartAggregate.FormatGetCartProductKey(cartProduct1.Id, "USD"), cartProduct1 },
                        { CartAggregate.FormatGetCartProductKey(cartProduct2.Id, "USD"), cartProduct2 }
                    };
                });

            _mapperMock
                .Setup(m => m.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cartProduct, _) => new LineItem
                {
                    ProductId = cartProduct.Id,
                });

            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ValidationRuleSet = ["default"];
            cartAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();

            // Act
            var newAggregate = await cartAggregate.AddItemsAsync(newCartItems);

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.ProductId == newCartItem1.ProductId);
            cartAggregate.Cart.Items.Should().Contain(x => x.ProductId == newCartItem2.ProductId);
        }

        [Fact]
        public async Task AddItemsAsync_ProductNotFound_AddsValidationError()
        {
            // Arrange
            var newCartItems = new List<NewCartItem> { new("missing-product", 1) };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ValidationRuleSet = ["default"];
            cartAggregate.Cart.Items = new List<LineItem>();

            // Act
            await cartAggregate.AddItemsAsync(newCartItems);

            // Assert
            cartAggregate.OperationValidationErrors.Should().ContainSingle()
                .Which.ErrorCode.Should().Be("CART_PRODUCT_UNAVAILABLE");
        }

        [Fact]
        public async Task AddItemsAsync_PreservesAllNewCartItemFields()
        {
            // Arrange
            var targetDate = new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            var newCartItem = new NewCartItem("prod-1", 3)
            {
                Comment = "test-comment",
                Price = 42.50m,
                CreatedDate = targetDate,
                OverrideQuantity = true,
            };

            var product = new CartProduct(new CatalogProduct { Id = "prod-1", IsActive = true, IsBuyable = true });
            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(product.Id, "USD"), product },
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(products);

            _mapperMock
                .Setup(m => m.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cp, _) => new LineItem { ProductId = cp.Id });

            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ValidationRuleSet = ["default"];
            cartAggregate.Cart.Items = new List<LineItem>();

            // Act
            await cartAggregate.AddItemsAsync(new List<NewCartItem> { newCartItem });

            // Assert
            var addedItem = cartAggregate.Cart.Items.Should().ContainSingle().Subject;
            addedItem.ProductId.Should().Be("prod-1");
            addedItem.Note.Should().Be("test-comment");
            addedItem.Quantity.Should().Be(3);
            addedItem.ListPrice.Should().Be(42.50m);
            addedItem.CreatedDate.Should().Be(targetDate);
        }

        #endregion AddItemsAsync

        #region ChangeItemPriceAsync

        [Fact]
        public async Task ChangeItemPriceAsync_LineItemNotFound_ShouldNotChangeItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            await cartAggregate.ChangeItemPriceAsync(new PriceAdjustment
            {
                LineItemId = _fixture.Create<string>(),
                LineItem = _fixture.Create<LineItem>(),
                NewPrice = _fixture.Create<decimal>(),
            });

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.ListPrice == lineItem.ListPrice && x.SalePrice == lineItem.SalePrice);
        }

        [Fact]
        public async Task ChangeItemPriceAsync_LineItemFound_ShouldChangeItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };
            var newPrice = _fixture.Create<decimal>();

            // Act
            await cartAggregate.ChangeItemPriceAsync(new PriceAdjustment
            {
                LineItem = lineItem,
                LineItemId = lineItem.Id,
                NewPrice = newPrice,
            });

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.ListPrice == newPrice && x.SalePrice == newPrice);
        }

        #endregion ChangeItemPriceAsync

        #region ChangeItemQuantityAsync

        [Fact]
        public async Task ChangeItemQuantityAsync_LineItemNotFound_ShouldThrowValidationException()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            var cartAggregateAfterChangeItemQty = await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment
            {
                LineItemId = _fixture.Create<string>(),
                NewQuantity = 5,
                CartProduct = _fixture.Create<CartProduct>(),
            });

            // Assert
            cartAggregateAfterChangeItemQty.OperationValidationErrors.Should().NotBeEmpty();
            cartAggregateAfterChangeItemQty.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_NOT_FOUND");
        }

        [Fact]
        public async Task ChangeItemQuantityAsync_QuantityNotMultipleOfPackSize_KeepsQuantityAndReturnsError()
        {
            // Arrange
            var (cartAggregate, lineItem, cartProduct) = CreateCartWithPackSizeItem(packSize: 6, quantity: 6);
            var salePriceBefore = lineItem.SalePrice;

            // Act
            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment
            {
                LineItem = lineItem,
                LineItemId = lineItem.Id,
                NewQuantity = 7,
                CartProduct = cartProduct,
            });

            // Assert
            lineItem.Quantity.Should().Be(6);
            lineItem.SalePrice.Should().Be(salePriceBefore);
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "PRODUCT_PACK_SIZE_LIMIT");
        }

        [Fact]
        public async Task ChangeItemQuantityAsync_QuantityMultipleOfPackSize_ChangesQuantity()
        {
            // Arrange
            var (cartAggregate, lineItem, cartProduct) = CreateCartWithPackSizeItem(packSize: 6, quantity: 6);

            // Act
            await cartAggregate.ChangeItemQuantityAsync(new ItemQtyAdjustment
            {
                LineItem = lineItem,
                LineItemId = lineItem.Id,
                NewQuantity = 12,
                CartProduct = cartProduct,
            });

            // Assert
            lineItem.Quantity.Should().Be(12);
            cartAggregate.OperationValidationErrors.Should().NotContain(x => x.ErrorCode == "PRODUCT_PACK_SIZE_LIMIT");
        }

        private (CartAggregate, LineItem, CartProduct) CreateCartWithPackSizeItem(int packSize, int quantity)
        {
            var cartAggregate = GetValidCartAggregate();

            var product = _fixture.Create<CatalogProduct>();
            product.PackSize = packSize;
            product.MinQuantity = null;
            product.MaxQuantity = null;
            product.TrackInventory = false;

            var lineItem = _fixture.Create<LineItem>();
            lineItem.ProductId = product.Id;
            lineItem.Quantity = quantity;
            lineItem.IsReadOnly = false;
            lineItem.IsGift = false;
            lineItem.IsConfigured = false;
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            return (cartAggregate, lineItem, new CartProduct(product));
        }

        #endregion ChangeItemQuantityAsync

        #region ChangeItemCommentAsync

        [Fact]
        public async Task ChangeItemCommentAsync_LineItemNotFound_ShouldNotChangeItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            await cartAggregate.ChangeItemCommentAsync(new NewItemComment(
                _fixture.Create<string>(),
                _fixture.Create<string>()
            ));

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.Note == lineItem.Note && x.Id == lineItem.Id);
        }

        [Fact]
        public async Task ChangeItemCommentAsync_LineItemFound_ShouldChangeItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };
            var newComment = _fixture.Create<string>();

            // Act
            await cartAggregate.ChangeItemCommentAsync(new NewItemComment(lineItem.Id, newComment));

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.Note == newComment && x.Id == lineItem.Id);
        }

        #endregion ChangeItemCommentAsync

        #region RemoveItemAsync

        [Fact]
        public async Task RemoveItemAsync_LineItemNotFound_ShouldNotRemoveItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            await cartAggregate.RemoveItemAsync(_fixture.Create<string>());

            // Assert
            cartAggregate.Cart.Items.Should().Contain(x => x.Id == lineItem.Id);
        }

        [Fact]
        public async Task RemoveItemAsync_LineItemFound_ShouldRemoveItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            await cartAggregate.RemoveItemAsync(lineItem.Id);

            // Assert
            cartAggregate.Cart.Items.Should().NotContain(x => x.Id == lineItem.Id);
        }

        #endregion RemoveItemAsync

        #region AddCouponAsync

        [Fact]
        public async Task AddCouponAsync_CouponNotFound_ShouldAddCoupon()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var coupon = _fixture.Create<string>();
            cartAggregate.Cart.Coupons = new List<string> { coupon };
            var newCoupon = _fixture.Create<string>();

            // Act
            await cartAggregate.AddCouponAsync(newCoupon);

            // Assert
            cartAggregate.Cart.Coupons.Should().Contain(newCoupon);
            cartAggregate.Cart.Coupons.Should().HaveCount(2);
        }

        [Fact]
        public async Task AddCouponAsync_CouponFound_ShouldContainOnlyOneCouponWithSameCode()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var coupon = _fixture.Create<string>();
            cartAggregate.Cart.Coupons = new List<string> { coupon };

            // Act
            await cartAggregate.AddCouponAsync(coupon);

            // Assert
            cartAggregate.Cart.Coupons.Should().ContainSingle(coupon);
        }

        #endregion AddCouponAsync

        #region RemoveCouponAsync

        [Fact]
        public async Task RemoveCouponAsync_CouponFound_ShouldRemoveCoupon()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var firstCoupon = _fixture.Create<string>();
            var secondCoupon = _fixture.Create<string>();

            cartAggregate.Cart.Coupons = new List<string>
            {
                firstCoupon,
                secondCoupon,
            };

            // Act
            await cartAggregate.RemoveCouponAsync(firstCoupon);

            // Assert
            cartAggregate.Cart.Coupons.Should().ContainSingle(secondCoupon);
        }

        [Fact]
        public async Task RemoveCouponAsync_CouponNotFound_ShouldPass()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var firstCoupon = _fixture.Create<string>();
            var notExistingCoupon = _fixture.Create<string>();

            cartAggregate.Cart.Coupons = new List<string> { firstCoupon };

            // Act
            await cartAggregate.RemoveCouponAsync(notExistingCoupon);

            // Assert
            cartAggregate.Cart.Coupons.Should().ContainSingle(firstCoupon);
        }

        [Fact]
        public async Task RemoveCouponAsync_Null_ShouldRemoveAllCoupons()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var firstCoupon = _fixture.Create<string>();
            var secondCoupon = _fixture.Create<string>();

            cartAggregate.Cart.Coupons = new List<string>
            {
                firstCoupon,
                secondCoupon,
            };

            // Act
            await cartAggregate.RemoveCouponAsync(null);

            // Assert
            cartAggregate.Cart.Coupons.Should().BeEmpty();
        }

        #endregion RemoveCouponAsync

        #region ClearAsync

        [Fact]
        public async Task ClearAsync_ShouldClearCartItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            cartAggregate.Cart.Items = new List<LineItem> { lineItem };

            // Act
            await cartAggregate.ClearAsync();

            // Assert
            cartAggregate.Cart.Items.Should().HaveCount(0);
        }

        #endregion ClearAsync

        #region AddShipmentAsync

        [Fact]
        public async Task AddShipmentAsync_ShipmentFound_MustContainSameShipment()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var shipment = new Shipment
            {
                ShipmentMethodCode = "shippingMethodCode",
                ShipmentMethodOption = "OptionName",
                Price = 777,
            };
            var shippingRate = new ShippingRate
            {
                OptionName = "OptionName",
                ShippingMethod = new StubShippingMethod("shippingMethodCode"),
                Rate = 777,
            };
            var shippingRates = new List<ShippingRate> { shippingRate };
            cartAggregate.Cart.Shipments = new List<Shipment> { shipment };

            // Act
            await cartAggregate.AddShipmentAsync(shipment, shippingRates);

            // Assert
            cartAggregate.Cart.Shipments.Should().Contain(shipment);
        }

        #endregion AddShipmentAsync

        #region RemoveShipmentAsync

        [Fact]
        public async Task RemoveShipmentAsync_ShipmentFound_ShouldRemoveShipment()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var fistShipment = new Shipment
            {
                Id = _fixture.Create<string>(),
            };
            var secondShipment = new Shipment
            {
                Id = _fixture.Create<string>(),
            };
            cartAggregate.Cart.Shipments = new List<Shipment>
            {
                fistShipment,
                secondShipment,
            };

            // Act
            await cartAggregate.RemoveShipmentAsync(fistShipment.Id);

            // Assert
            cartAggregate.Cart.Shipments.Should().ContainSingle(x => x.Id == secondShipment.Id);
        }

        #endregion RemoveShipmentAsync

        #region AddPaymentAsync

        [Fact]
        public async Task AddPaymentAsync_PaymentFound_MustContainSamePayment()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var payment = _fixture.Create<Payment>();
            payment.PaymentGatewayCode = null;
            var paymentMethod = _fixture.Create<PaymentMethod>();
            var paymentMethods = new List<PaymentMethod> { paymentMethod };
            cartAggregate.Cart.Payments = new List<Payment> { payment };

            // Act
            await cartAggregate.AddPaymentAsync(payment, paymentMethods);

            // Assert
            cartAggregate.Cart.Payments.Should().Contain(payment);
        }

        #endregion AddPaymentAsync

        #region MergeWithCartAsync

        [Fact]
        public async Task MergeWithCartAsync_CartsHaveItems_ItemsMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var currencyCode = "USD";

            var sourceProduct1 = _fixture.Create<CartProduct>();
            var sourceProduct2 = _fixture.Create<CartProduct>();

            sourceProduct1.Id = "source1";
            sourceProduct2.Id = "source2";

            var sourceLineItem1 = _fixture.Create<LineItem>();
            sourceLineItem1.ProductId = sourceProduct1.Id;
            sourceLineItem1.IsConfigured = false;

            var sourceLineItem2 = _fixture.Create<LineItem>();
            sourceLineItem2.ProductId = sourceProduct2.Id;
            sourceLineItem2.IsConfigured = false;

            sourceLineItem1.Currency = sourceLineItem2.Currency = currencyCode;

            sourceAggregate.Cart.Items = new List<LineItem> { sourceLineItem1, sourceLineItem2 };

            sourceAggregate.CartProducts.Add(sourceAggregate.GetCartProductKey(sourceLineItem1), sourceProduct1);
            sourceAggregate.CartProducts.Add(sourceAggregate.GetCartProductKey(sourceLineItem2), sourceProduct2);

            var destinationAggregate = GetValidCartAggregate();

            var destinationProduct1 = _fixture.Create<CartProduct>();
            destinationProduct1.Id = "dest1";

            var destinationLineItem1 = _fixture.Create<LineItem>();
            destinationLineItem1.ProductId = destinationProduct1.Id;
            destinationLineItem1.IsConfigured = false;

            var destinationLineItem2 = _fixture.Create<LineItem>();
            destinationLineItem2.ProductId = sourceProduct2.Id;
            destinationLineItem2.IsConfigured = false;
            var quantity = destinationLineItem2.Quantity;

            destinationLineItem1.Currency = destinationLineItem2.Currency = currencyCode;

            destinationAggregate.Cart.Items = new List<LineItem> { destinationLineItem1, destinationLineItem2 };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Items.Should().HaveCount(3);
            destinationAggregate.Cart.Items.Should().Contain(x => x.ProductId == sourceLineItem1.ProductId && x.Quantity == sourceLineItem1.Quantity);
            destinationAggregate.Cart.Items.Should().Contain(x => x.ProductId == destinationLineItem1.ProductId && x.Quantity == destinationLineItem1.Quantity);
            destinationAggregate.Cart.Items.Should().Contain(x => x.ProductId == destinationLineItem2.ProductId && x.Quantity == sourceLineItem2.Quantity + quantity);
        }

        [Fact]
        public async Task MergeWithCartAsync_CartsHaveCoupons_CouponsMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sourceCoupon1 = _fixture.Create<string>();
            var sourceCoupon2 = _fixture.Create<string>();

            sourceAggregate.Cart.Coupons = new List<string> { sourceCoupon1, sourceCoupon2 };

            var destinationAggregate = GetValidCartAggregate();
            var destinationCoupon1 = _fixture.Create<string>();

            destinationAggregate.Cart.Coupons = new List<string> { destinationCoupon1, sourceCoupon2 };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Coupons.Should().HaveCount(3);
            destinationAggregate.Cart.Coupons.Should().Contain(sourceCoupon1);
            destinationAggregate.Cart.Coupons.Should().Contain(sourceCoupon2);
            destinationAggregate.Cart.Coupons.Should().Contain(destinationCoupon1);
        }

        [Fact]
        public async Task MergeWithCartAsync_TargetCartHasShipments_ShipmentNotMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sourceShipment = _fixture.Create<Shipment>();

            sourceAggregate.Cart.Shipments = new List<Shipment> { sourceShipment };

            var destinationAggregate = GetValidCartAggregate();
            var destinationShipment = _fixture.Create<Shipment>();

            destinationAggregate.Cart.Shipments = new List<Shipment> { destinationShipment };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Shipments.Should().HaveCount(1);
            destinationAggregate.Cart.Shipments.Should().Contain(destinationShipment);
        }

        [Fact]
        public async Task MergeWithCartAsync_TargetCartDoesntHaveShipments_ShipmentMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sourceShipment = _fixture.Create<Shipment>();

            sourceAggregate.Cart.Shipments = new List<Shipment> { sourceShipment };

            var destinationAggregate = GetValidCartAggregate();

            destinationAggregate.Cart.Shipments = new List<Shipment>();

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Shipments.Should().HaveCount(1);
            destinationAggregate.Cart.Shipments.Should().Contain(sourceShipment);
        }

        [Fact]
        public async Task MergeWithCartAsync_TargetCartHasPayments_PaymentNotMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();

            var sourcePayment = _fixture.Create<Payment>();

            sourceAggregate.Cart.Payments = new List<Payment> { sourcePayment };

            var destinationAggregate = GetValidCartAggregate();
            var destinationPayments = _fixture.Create<Payment>();

            destinationAggregate.Cart.Payments = new List<Payment> { destinationPayments };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Payments.Should().HaveCount(1);
            destinationAggregate.Cart.Payments.Should().Contain(destinationPayments);
        }

        [Fact]
        public async Task MergeWithCartAsync_TargetCartDoesntHavePayments_PaymentMerged()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Items = Enumerable.Empty<LineItem>().ToList();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();

            var sourcePayment = _fixture.Create<Payment>();

            sourceAggregate.Cart.Payments = new List<Payment> { sourcePayment };

            var destinationAggregate = GetValidCartAggregate();

            destinationAggregate.Cart.Payments = new List<Payment>();

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Payments.Should().HaveCount(1);
            destinationAggregate.Cart.Payments.Should().Contain(sourcePayment);
        }

        [Fact]
        public async Task MergeWithCartAsync_ConfiguredItemsSameProduct_KeptSeparate()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sharedProduct = _fixture.Create<CartProduct>();
            sharedProduct.Id = "shared-product";

            var sourceConfiguredItem = _fixture.Create<LineItem>();
            sourceConfiguredItem.ProductId = sharedProduct.Id;
            sourceConfiguredItem.IsConfigured = true;
            sourceConfiguredItem.ConfigurationItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-A", ProductId = "component-A" },
            };
            var sourceQuantity = sourceConfiguredItem.Quantity;

            sourceAggregate.Cart.Items = new List<LineItem> { sourceConfiguredItem };
            sourceAggregate.CartProducts.Add(sourceAggregate.GetCartProductKey(sourceConfiguredItem), sharedProduct);

            var destinationAggregate = GetValidCartAggregate();

            var destinationConfiguredItem = _fixture.Create<LineItem>();
            destinationConfiguredItem.ProductId = sharedProduct.Id;
            destinationConfiguredItem.IsConfigured = true;
            destinationConfiguredItem.ConfigurationItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-B", ProductId = "component-B" },
            };
            var destinationQuantity = destinationConfiguredItem.Quantity;

            destinationAggregate.Cart.Items = new List<LineItem> { destinationConfiguredItem };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Items.Should().HaveCount(2);
            destinationAggregate.Cart.Items.Should().OnlyContain(x => x.IsConfigured && x.ProductId == sharedProduct.Id);
            destinationAggregate.Cart.Items.Should().Contain(x => x.Quantity == destinationQuantity
                && x.ConfigurationItems.Any(c => c.SectionId == "section-B"));
            destinationAggregate.Cart.Items.Should().Contain(x => x.Quantity == sourceQuantity
                && x.ConfigurationItems.Any(c => c.SectionId == "section-A"));
        }

        [Fact]
        public async Task MergeWithCartAsync_NewConfiguredAndExistingSimple_KeptSeparate()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sharedProduct = _fixture.Create<CartProduct>();
            sharedProduct.Id = "shared-product";

            var sourceConfiguredItem = _fixture.Create<LineItem>();
            sourceConfiguredItem.ProductId = sharedProduct.Id;
            sourceConfiguredItem.IsConfigured = true;
            sourceConfiguredItem.ConfigurationItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-A", ProductId = "component-A" },
            };
            var sourceQuantity = sourceConfiguredItem.Quantity;

            sourceAggregate.Cart.Items = new List<LineItem> { sourceConfiguredItem };
            sourceAggregate.CartProducts.Add(sourceAggregate.GetCartProductKey(sourceConfiguredItem), sharedProduct);

            var destinationAggregate = GetValidCartAggregate();

            var destinationSimpleItem = _fixture.Create<LineItem>();
            destinationSimpleItem.ProductId = sharedProduct.Id;
            destinationSimpleItem.IsConfigured = false;
            destinationSimpleItem.ConfigurationItems = null;
            var destinationQuantity = destinationSimpleItem.Quantity;

            destinationAggregate.Cart.Items = new List<LineItem> { destinationSimpleItem };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Items.Should().HaveCount(2);
            destinationAggregate.Cart.Items.Should().Contain(x => !x.IsConfigured
                && x.ProductId == sharedProduct.Id
                && x.Quantity == destinationQuantity);
            destinationAggregate.Cart.Items.Should().Contain(x => x.IsConfigured
                && x.ProductId == sharedProduct.Id
                && x.Quantity == sourceQuantity);
        }

        [Fact]
        public async Task MergeWithCartAsync_NewSimpleAndExistingConfigured_KeptSeparate()
        {
            // Arrange
            var sourceAggregate = GetValidCartAggregate();
            sourceAggregate.Cart.Coupons = Enumerable.Empty<string>().ToList();
            sourceAggregate.Cart.Shipments = Enumerable.Empty<Shipment>().ToList();
            sourceAggregate.Cart.Payments = Enumerable.Empty<Payment>().ToList();

            var sharedProduct = _fixture.Create<CartProduct>();
            sharedProduct.Id = "shared-product";

            var sourceSimpleItem = _fixture.Create<LineItem>();
            sourceSimpleItem.ProductId = sharedProduct.Id;
            sourceSimpleItem.IsConfigured = false;
            sourceSimpleItem.ConfigurationItems = null;
            var sourceQuantity = sourceSimpleItem.Quantity;

            sourceAggregate.Cart.Items = new List<LineItem> { sourceSimpleItem };
            sourceAggregate.CartProducts.Add(sourceAggregate.GetCartProductKey(sourceSimpleItem), sharedProduct);

            var destinationAggregate = GetValidCartAggregate();

            var destinationConfiguredItem = _fixture.Create<LineItem>();
            destinationConfiguredItem.ProductId = sharedProduct.Id;
            destinationConfiguredItem.IsConfigured = true;
            destinationConfiguredItem.ConfigurationItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-A", ProductId = "component-A" },
            };
            var destinationQuantity = destinationConfiguredItem.Quantity;

            destinationAggregate.Cart.Items = new List<LineItem> { destinationConfiguredItem };

            // Act
            await destinationAggregate.MergeWithCartAsync(sourceAggregate);

            // Assert
            destinationAggregate.Cart.Items.Should().HaveCount(2);
            destinationAggregate.Cart.Items.Should().Contain(x => x.IsConfigured
                && x.ProductId == sharedProduct.Id
                && x.Quantity == destinationQuantity);
            destinationAggregate.Cart.Items.Should().Contain(x => !x.IsConfigured
                && x.ProductId == sharedProduct.Id
                && x.Quantity == sourceQuantity);
        }

        #endregion MergeWithCartAsync

        #region ValidateAsync

        [Fact]
        public async Task ValidateAsync_CartValid_ResultsCached()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            _cartValidationContextFactoryMock
                .Setup(x => x.CreateValidationContextAsync(cartAggregate))
                .ReturnsAsync(new CartValidationContext());

            // Act
            var errors = await cartAggregate.ValidateAsync("default");

            // Assert
            errors.Should().BeEmpty();
        }

        [Fact]
        public async Task ValidateAsync_MissAndHit_SyncObsoleteMirror()
        {
            // Arrange
            // VCST-6089 stop-gap: the deprecated GetValidationErrors() reads the CartValidationErrors mirror, which a
            // cache hit used to leave untouched. After "items" (with errors) and then "default" (clean), re-requesting
            // "items" left the mirror on the clean "default" result, so a caller still on the deprecated read saw no
            // errors for the ruleSet it had just validated. Both halves are pinned: the mirror must follow the
            // requested ruleSet after a miss and after a hit, so they survive when the VC0015 mirror is replaced.
            var cartAggregate = GetValidCartAggregate();

            var invalidLineItem = new LineItem
            {
                Id = "line-1",
                ProductId = "product-1",
                Currency = CURRENCY_CODE,
                IsGift = false,
                SelectedForCheckout = true,
                Quantity = ModuleConstants.LineItemQualityLimit + 1,
            };
            cartAggregate.Cart.Items = new List<LineItem> { invalidLineItem };

            _cartValidationContextFactoryMock
                .Setup(x => x.CreateValidationContextAsync(cartAggregate))
                .ReturnsAsync(new CartValidationContext());

            // Act
#pragma warning disable VC0016 // The deprecated read is exactly what this test pins
            var missErrors = await cartAggregate.ValidateAsync(ModuleConstants.ValidationRuleSets.Items);
            var mirrorAfterMiss = cartAggregate.GetValidationErrors();

            await cartAggregate.ValidateAsync(ModuleConstants.ValidationRuleSets.Default);

            var hitErrors = await cartAggregate.ValidateAsync(ModuleConstants.ValidationRuleSets.Items);
            var mirrorAfterHit = cartAggregate.GetValidationErrors();
#pragma warning restore VC0016

            // Assert
            hitErrors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_LIMIT");
            mirrorAfterMiss.Should().Equal(missErrors);
            mirrorAfterHit.Should().Equal(hitErrors);
        }

        #endregion ValidateAsync

        #region GetLineItemValidationErrorsAsync

        [Fact]
        public async Task GetLineItemValidationErrorsAsync_AfterCacheCleared_RevalidatesAndReturnsLineItemErrors()
        {
            // Arrange
            // Regression guard for VCST-5234: after a save clears the validation cache, the per-line
            // validationErrors/isValid resolvers must still re-validate (like the cart-level resolver)
            // instead of reading the now-empty obsolete sync store.
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ValidationRuleSet = ["default"];

            var invalidLineItem = new LineItem
            {
                Id = "line-1",
                ProductId = "product-1",
                Currency = CURRENCY_CODE,
                IsGift = false,
                SelectedForCheckout = true,
                Quantity = ModuleConstants.LineItemQualityLimit + 1,
            };
            cartAggregate.Cart.Items = new List<LineItem> { invalidLineItem };

            _cartValidationContextFactoryMock
                .Setup(x => x.CreateValidationContextAsync(cartAggregate))
                .ReturnsAsync(new CartValidationContext());

            // Simulate CartAggregateRepository.SaveAsync(), which clears the validation cache.
            cartAggregate.ClearValidationCache();

            // Act
            var errors = await cartAggregate.GetLineItemValidationErrorsAsync(invalidLineItem);

            // Assert
            errors.Should().Contain(x => x.ErrorCode == "LINE_ITEM_LIMIT" && x.ObjectId == invalidLineItem.Id);
        }

        #endregion GetLineItemValidationErrorsAsync

        #region ValidateAsync extensibility

        [Fact]
        public async Task ValidateAsync_DerivedOverridesValidateAsync_OverrideParticipatesInValidation()
        {
            // Arrange
            // Extensibility guard: derived aggregates (module customizations) override the virtual
            // ValidateAsync(string) to append their own validation results, calling base to run the
            // built-in validation first.
            var aggregate = new ExtendedCartAggregate(
                _marketingPromoEvaluatorMock.Object,
                _shoppingCartTotalsCalculatorMock.Object,
                _taxProviderSearchServiceMock.Object,
                _cartProductServiceMock.Object,
                _dynamicPropertyUpdaterService.Object,
                _mapperMock.Object,
                _memberService.Object,
                _genericPipelineLauncherMock.Object,
                _fileUploadService.Object,
                _cartValidationContextFactoryMock.Object,
                _cartItemBuilder,
                _cartValidatorRegistry);
            aggregate.GrabCart(GetCart(), GetStore(), GetMember(), GetCurrency());

            _cartValidationContextFactoryMock
                .Setup(x => x.CreateValidationContextAsync(aggregate))
                .ReturnsAsync(new CartValidationContext());

            // Act
            var errors = await aggregate.ValidateAsync("default");

            // Assert
            errors.Should().Contain(x => x.ErrorCode == ExtendedCartAggregate.CustomErrorCode);
        }

        private class ExtendedCartAggregate : CartAggregate
        {
            public const string CustomErrorCode = "CUSTOM_VALIDATION_ERROR";

            public ExtendedCartAggregate(
                MarketingModule.Core.Services.IMarketingPromoEvaluator marketingEvaluator,
                CartModule.Core.Services.IShoppingCartTotalsCalculator cartTotalsCalculator,
                Platform.Core.Modularity.IOptionalDependency<TaxModule.Core.Services.ITaxProviderSearchService> taxProviderSearchService,
                ICartProductService cartProductService,
                Xapi.Core.Services.IDynamicPropertyUpdaterService dynamicPropertyUpdaterService,
                IXCartMapper mapper,
                CustomerModule.Core.Services.IMemberService memberService,
                Xapi.Core.Pipelines.IGenericPipelineLauncher pipeline,
                FileExperienceApi.Core.Services.IFileUploadService fileUploadService,
                ICartValidationContextFactory cartValidationContextFactory,
                ICartItemBuilder cartItemBuilder,
                ICartValidatorRegistry cartValidatorRegistry)
                : base(marketingEvaluator, cartTotalsCalculator, taxProviderSearchService, cartProductService, dynamicPropertyUpdaterService, mapper, memberService, pipeline,
                    fileUploadService, cartValidationContextFactory, cartItemBuilder, cartValidatorRegistry)
            {
            }

            public override async Task<IList<ValidationFailure>> ValidateAsync(string ruleSet)
            {
                var errors = await base.ValidateAsync(ruleSet);

                return errors
                    .Concat(new[] { new CartValidationError("TestEntity", "test-id", "Custom validation error", CustomErrorCode) })
                    .ToList();
            }
        }

        #endregion ValidateAsync extensibility

        #region ValidateCouponAsync

        [Fact]
        public async Task ValidateCouponAsync_ValidCoupon_CouponValidated()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            lineItem.SelectedForCheckout = true;
            cartAggregate.Cart.Items = [lineItem];

            var coupon = _fixture.Create<string>();
            var context = new PromotionEvaluationContext
            {
                Coupon = coupon,
            };

            var stub = new PromotionResult();
            stub.Rewards.Add(new StubPromotionReward
            {
                Coupon = coupon,
                IsValid = true,
            });

            _marketingPromoEvaluatorMock
               .Setup(x => x.EvaluatePromotionAsync(It.Is<PromotionEvaluationContext>(x => x.Coupon == coupon)))
               .ReturnsAsync(stub);

            _genericPipelineLauncherMock
                .Setup(x => x.Execute(It.IsAny<PromotionEvaluationContextCartMap>()))
                .Callback<PromotionEvaluationContextCartMap>(x =>
                {
                    x.PromotionEvaluationContext = context;
                });

            // Act
            var result = await cartAggregate.ValidateCouponAsync(coupon);

            // Assert
            result.Should().BeTrue();
        }

        // VCST-5233: a coupon stored in non-uppercase case (the promotion engine + DB match
        // case-insensitively and DynamicPromotion stamps the reward with the stored canonical
        // code) must still validate when the entered code differs only in case. Mirrors the
        // case-insensitive handling already used by AddCouponAsync/RemoveCouponAsync.
        [Fact]
        public async Task ValidateCouponAsync_CaseInsensitiveMatch_CouponValidated()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            lineItem.SelectedForCheckout = true;
            cartAggregate.Cart.Items = [lineItem];

            // Stored/canonical coupon code as returned by the promotion engine.
            var storedCoupon = "agent";
            // Entered code differs only in case (what the shopper submits).
            var enteredCoupon = "AGENT";

            var context = new PromotionEvaluationContext
            {
                Coupon = enteredCoupon,
            };

            var stub = new PromotionResult();
            stub.Rewards.Add(new StubPromotionReward
            {
                Coupon = storedCoupon,
                IsValid = true,
            });

            _marketingPromoEvaluatorMock
               .Setup(x => x.EvaluatePromotionAsync(It.Is<PromotionEvaluationContext>(x => x.Coupon == enteredCoupon)))
               .ReturnsAsync(stub);

            _genericPipelineLauncherMock
                .Setup(x => x.Execute(It.IsAny<PromotionEvaluationContextCartMap>()))
                .Callback<PromotionEvaluationContextCartMap>(x =>
                {
                    x.PromotionEvaluationContext = context;
                });

            // Act
            var result = await cartAggregate.ValidateCouponAsync(enteredCoupon);

            // Assert
            result.Should().BeTrue();
        }

        [Fact]
        public void Coupons_CaseInsensitiveMatch_ReportsAppliedSuccessfully()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();

            // Stored/canonical coupon code stamped onto the applied discount by the engine.
            var storedCoupon = "agent";
            // Entered code differs only in case (what the shopper added to the cart).
            var enteredCoupon = "AGENT";

            cartAggregate.Cart.Coupons = new List<string> { enteredCoupon };
            cartAggregate.Cart.Discounts = new List<Discount>
            {
                new Discount { Coupon = storedCoupon },
            };

            // Act
            var couponState = cartAggregate.Coupons.Single(x => x.Code == enteredCoupon);

            // Assert
            couponState.IsAppliedSuccessfully.Should().BeTrue();
        }

        #endregion ValidateCouponAsync

        #region EvaluatePromotionsAsync(PromotionEvaluationContext evalContext)

        [Fact]
        public async Task EvaluatePromotionsAsync_HasCart_PromotionEvaluated()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = _fixture.Create<LineItem>();
            lineItem.SelectedForCheckout = true;
            cartAggregate.Cart.Items = [lineItem];

            var context = new PromotionEvaluationContext();

            var promoResult = new PromotionResult();
            var promoReward = new StubPromotionReward
            {
                Id = _fixture.Create<string>(),
                IsValid = true,
            };
            promoResult.Rewards.Add(promoReward);

            _marketingPromoEvaluatorMock
               .Setup(x => x.EvaluatePromotionAsync(It.Is<PromotionEvaluationContext>(x => x == context)))
               .ReturnsAsync(promoResult);

            _genericPipelineLauncherMock
                .Setup(x => x.Execute(It.IsAny<PromotionEvaluationContextCartMap>()))
                .Callback<PromotionEvaluationContextCartMap>(x =>
                {
                    x.PromotionEvaluationContext = context;
                });

            // Act
            var result = await cartAggregate.EvaluatePromotionsAsync();

            // Assert
            result.Rewards.Should().ContainSingle(x => x.Id == promoReward.Id);
        }

        #endregion EvaluatePromotionsAsync(PromotionEvaluationContext evalContext)

        #region RecalculateAsync

        [Fact]
        public async Task RecalculateAsync_HasPromoRewards_CalculateTotalsCalled()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.Cart.Items = new List<LineItem> { _fixture.Create<LineItem>() };

            var promoResult = new PromotionResult();
            var promoReward = new StubPromotionReward
            {
                Id = _fixture.Create<string>(),
                IsValid = true,
            };
            promoResult.Rewards.Add(promoReward);

            _marketingPromoEvaluatorMock
               .Setup(x => x.EvaluatePromotionAsync(It.IsAny<PromotionEvaluationContext>()))
               .ReturnsAsync(promoResult);

            // Act
            await cartAggregate.RecalculateAsync();

            // Assert
            _shoppingCartTotalsCalculatorMock.Verify(x => x.CalculateTotals(It.Is<ShoppingCart>(x => x == cartAggregate.Cart)), Times.Exactly(2));
        }

        public static IEnumerable<object[]> Data =>
        [
            //                                                                         Expected        Expected  Expected       Expected
            // MidpointRounding,             ListPrice, Quantity, RewardAmount, Round, DiscountAmount, SubTotal, DiscountTotal, Total
            [MidpointRounding.AwayFromZero, 49.95m, 10, 10m, false, 4.995m, 499.50m, 49.90m, 449.60m],
            [MidpointRounding.ToZero, 49.95m, 10, 10m, false, 4.995m, 499.50m, 50.00m, 449.50m],
            [MidpointRounding.AwayFromZero, 49.95m, 10, 10m, true, 5.000m, 499.50m, 50.00m, 449.50m],
            [MidpointRounding.ToZero, 49.95m, 10, 10m, true, 4.990m, 499.50m, 49.90m, 449.60m],

            [MidpointRounding.AwayFromZero, 0.01m, 10, 10m, false, 0.001m, 0.10m, 0.00m, 0.10m],
            [MidpointRounding.ToZero, 0.01m, 10, 10m, false, 0.001m, 0.10m, 0.10m, 0.00m],
            [MidpointRounding.AwayFromZero, 0.01m, 10, 10m, true, 0.000m, 0.10m, 0.00m, 0.10m],
            [MidpointRounding.ToZero, 0.01m, 10, 10m, true, 0.000m, 0.10m, 0.00m, 0.10m],

            // VCST-6824: the unit price is rounded once (by the midpoint mode) and the line is that price times the quantity; the discount is the remainder
            [MidpointRounding.AwayFromZero, 7.50m, 1, 3m, false, 0.225m, 7.50m, 0.22m, 7.28m],
            [MidpointRounding.ToZero, 7.50m, 1, 3m, false, 0.225m, 7.50m, 0.23m, 7.27m],
            [MidpointRounding.AwayFromZero, 7.50m, 1, 3m, true, 0.230m, 7.50m, 0.23m, 7.27m],
            [MidpointRounding.ToZero, 7.50m, 1, 3m, true, 0.220m, 7.50m, 0.22m, 7.28m],

            [MidpointRounding.AwayFromZero, 422.50m, 1, 45m, false, 190.125m, 422.50m, 190.12m, 232.38m],
            [MidpointRounding.ToZero, 422.50m, 1, 45m, false, 190.125m, 422.50m, 190.13m, 232.37m],
            [MidpointRounding.AwayFromZero, 422.50m, 10, 45m, false, 190.125m, 4225.00m, 1901.20m, 2323.80m],
            [MidpointRounding.ToZero, 422.50m, 10, 45m, false, 190.125m, 4225.00m, 1901.30m, 2323.70m],
            [MidpointRounding.AwayFromZero, 422.50m, 1, 45m, true, 190.130m, 422.50m, 190.13m, 232.37m],
            [MidpointRounding.ToZero, 422.50m, 1, 45m, true, 190.120m, 422.50m, 190.12m, 232.38m],
            [MidpointRounding.AwayFromZero, 422.50m, 10, 45m, true, 190.130m, 4225.00m, 1901.30m, 2323.70m],
            [MidpointRounding.ToZero, 422.50m, 10, 45m, true, 190.120m, 4225.00m, 1901.20m, 2323.80m],
        ];

        [Theory]
        [MemberData(nameof(Data))]
        public async Task RecalculateAsync_DiscountAppliedProperly(
            MidpointRounding midpointRounding,
            decimal listPrice,
            int quantity,
            decimal rewardAmount,
            bool roundRewardAmountPerItem,
            decimal expectedDiscountAmount,
            decimal expectedSubTotal,
            decimal expectedDiscountTotal,
            decimal expectedTotal)
        {
            // Arrange
            var currency = _fixture.Create<Currency>();
            currency.MidpointRounding = midpointRounding.ToString();

            var lineItem = new LineItem
            {
                Currency = currency.Code,
                ListPrice = listPrice,
                SalePrice = listPrice,
                Quantity = quantity,
            };

            var cart = new ShoppingCart
            {
                Currency = currency.Code,
                Items = new List<LineItem> { lineItem },
            };

            var cartAggregate = GetValidCartAggregate(cart, currency);

            var promotionResult = new PromotionResult();
            var reward = new CatalogItemAmountReward
            {
                Amount = rewardAmount,
                AmountType = RewardAmountType.Relative,
                RoundAmountPerItem = roundRewardAmountPerItem,
                IsValid = true,
            };
            promotionResult.Rewards.Add(reward);

            _marketingPromoEvaluatorMock
                .Setup(x => x.EvaluatePromotionAsync(It.IsAny<PromotionEvaluationContext>()))
                .ReturnsAsync(promotionResult);

            // Act
            await cartAggregate.RecalculateAsync();

            // Assert
            Assert.Equal(expectedSubTotal, cart.SubTotal);
            Assert.Equal(expectedDiscountTotal, cart.DiscountTotal);
            Assert.Equal(expectedTotal, cart.Total);

            Assert.Equal(expectedSubTotal, lineItem.ListTotal);
            Assert.Equal(expectedDiscountAmount, lineItem.DiscountAmount);
            Assert.Equal(expectedDiscountTotal, lineItem.DiscountTotal);
            Assert.Equal(expectedTotal, lineItem.ExtendedPrice);
            Assert.Equal(roundRewardAmountPerItem, lineItem.IsDiscountAmountRounded);
        }

        #endregion RecalculateAsync

        #region AddCartAddressAsync

        [Fact]
        public async Task AddOrUpdateCartAddressByTypeAsync_AddressExists_ShouldUpdateAddress()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var oldAddress = new Address
            {
                Name = "existing_address",
                AddressType = AddressType.BillingAndShipping,
            };
            cartAggregate.Cart.Addresses = new List<Address> { oldAddress };

            var newAddress = new Address
            {
                Name = "new_address",
                Key = "key",
                AddressType = AddressType.BillingAndShipping,
            };

            // Act
            await cartAggregate.AddOrUpdateCartAddressByTypeAsync(newAddress);

            // Assert
            newAddress.Key.Should().BeNull();
            cartAggregate.Cart.Addresses.Should().ContainSingle(x => x.Name.EqualsIgnoreCase(newAddress.Name)).And.NotContain(x => x.Name.EqualsIgnoreCase(oldAddress.Name));
        }

        [Theory]
        [InlineData(AddressType.Billing)]
        [InlineData(AddressType.Shipping)]
        [InlineData(AddressType.BillingAndShipping)]
        [InlineData(AddressType.Pickup)]
        public async Task AddOrUpdateCartAddressByTypeAsync_PaymentAndShipmentExist_ShouldNotUpdatePaymentAndShipmentAddresses(AddressType addressType)
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();

            var newAddress = new Address
            {
                Name = "new_address",
                AddressType = addressType,
            };

            // Act
            await cartAggregate.AddOrUpdateCartAddressByTypeAsync(newAddress);

            // Assert
            cartAggregate.Cart.Shipments.Select(x => x.DeliveryAddress).Should().NotContain(x => x.Name.EqualsIgnoreCase(newAddress.Name));
            cartAggregate.Cart.Payments.Select(x => x.BillingAddress).Should().NotContain(x => x.Name.EqualsIgnoreCase(newAddress.Name));
        }

        #endregion AddCartAddressAsync

        #region AddConfigurationItemAsync

        [Fact]
        public async Task AddConfigurationItemAsync_Variation_NewProduct_ShouldAddNewConfigurationItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-M",
                Code = "SHIRT-M",
                Name = "Shirt Size M",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption
                {
                    ProductId = "shirt-size-M",
                    Quantity = 2,
                    SelectedForCheckout = false,
                },
            };

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Setup mock to return variation product when requested
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-M") ? products : [];
                });

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            var addedItem = lineItem.ConfigurationItems.First();
            addedItem.ProductId.Should().Be("shirt-size-M");
            addedItem.Quantity.Should().Be(2);
            addedItem.SectionId.Should().Be("size");
            addedItem.Type.Should().Be("Variation");
            addedItem.SelectedForCheckout.Should().BeFalse();
        }

        [Fact]
        public async Task AddConfigurationItemAsync_Variation_ExistingProduct_ShouldUpdateQuantity()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 2,
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { existingConfigItem },
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-M",
                Code = "SHIRT-M",
                Name = "Shirt Size M",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption
                {
                    ProductId = "shirt-size-M",
                    Quantity = 5,
                    SelectedForCheckout = false,
                },
            };

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Setup mock to return variation product when requested
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-M") ? products : [];
                });


            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1, "Should update existing item, not create new");
            var updatedItem = lineItem.ConfigurationItems.First();
            updatedItem.ProductId.Should().Be("shirt-size-M");
            updatedItem.Quantity.Should().Be(5, "Quantity should be updated");
            updatedItem.SectionId.Should().Be("size");
            updatedItem.Type.Should().Be("Variation");
            updatedItem.SelectedForCheckout.Should().BeFalse();
        }

        [Fact]
        public async Task AddConfigurationItemAsync_Product_ShouldUpdateExistingConfigurationItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "old-color",
                SectionId = "color",
                Type = "Product",
                Quantity = 1,
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { existingConfigItem },
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "new-color",
                Code = "COLOR-BLUE",
                Name = "Blue Color",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSection = new ProductConfigurationSection
            {
                SectionId = "color",
                Type = "Product",
                Option = new ConfigurableProductOption
                {
                    ProductId = "new-color",
                    Quantity = 1,
                    SelectedForCheckout = false,
                },
            };

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Setup mock to return product when requested
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "new-color" || x.ProductId == "old-color") ? products : [];
                });

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1, "Product type should update existing item, not add new");
            var updatedItem = lineItem.ConfigurationItems.First();
            updatedItem.ProductId.Should().Be("new-color", "ProductId should be updated");
            updatedItem.SectionId.Should().Be("color");
            updatedItem.Type.Should().Be("Product");
            updatedItem.SelectedForCheckout.Should().BeFalse();
        }

        [Fact]
        public async Task AddConfigurationItemAsync_InvalidLineItem_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1 },
            };

            // Act
            await cartAggregate.AddConfigurationItemAsync("non-existent-line-item", configSection);

            // Assert
            cartAggregate.OperationValidationErrors.Should().HaveCountGreaterThan(0);
            cartAggregate.OperationValidationErrors.Should().Contain(e => e.ErrorCode == "CONFIGURED_LINE_ITEM_NOT_FOUND");
        }

        [Fact]
        public async Task AddConfigurationItemAsync_WithSectionName_StampsSectionNameOnNewItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey("configurable-product", null)] = new CartProduct(new CatalogProduct { Id = "configurable-product", Code = "CONF-PROD" });

            var cartProduct = new CartProduct(new CatalogProduct { Id = "shirt-size-M", Code = "SHIRT-M", Name = "Shirt Size M" });

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                SectionName = "Size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1, SelectedForCheckout = true },
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string, string)>>()))
                .ReturnsAsync((CartAggregate agg, IList<(string CurrencyCode, string ProductId)> pairs) =>
                    pairs.Where(p => p.ProductId == "shirt-size-M")
                        .ToDictionary(p => agg.GetCartProductKey(p.ProductId, p.CurrencyCode), _ => cartProduct));

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Single().SectionName.Should().Be("Size",
                "an enriched section must stamp its catalog SectionName onto the newly created ConfigurationItem");
        }

        [Fact]
        public async Task AddConfigurationItemAsync_EmptySectionName_DoesNotWipeExistingSectionName()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 1,
                SectionName = "Size",
            };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { existingConfigItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey("configurable-product", null)] = new CartProduct(new CatalogProduct { Id = "configurable-product", Code = "CONF-PROD" });

            var cartProduct = new CartProduct(new CatalogProduct { Id = "shirt-size-M", Code = "SHIRT-M", Name = "Shirt Size M" });

            // Section arrives un-enriched (no SectionName), matching the existing item by Type + SectionId
            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                SectionName = null,
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 3, SelectedForCheckout = true },
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string, string)>>()))
                .ReturnsAsync((CartAggregate agg, IList<(string CurrencyCode, string ProductId)> pairs) =>
                    pairs.Where(p => p.ProductId == "shirt-size-M")
                        .ToDictionary(p => agg.GetCartProductKey(p.ProductId, p.CurrencyCode), _ => cartProduct));

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Single().SectionName.Should().Be("Size",
                "an un-enriched (empty) SectionName must not overwrite the persisted one");
        }

        #endregion AddConfigurationItemAsync

        #region AddConfigurationItemsAsync

        [Fact]
        public async Task AddConfigurationItemsAsync_ShouldAddMultipleConfigurationItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 2 },
                },
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-L", Quantity = 3 },
                },
            };

            var cartProducts = new[]
            {
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-M",
                    Code = "SHIRT-M",
                    Name = "Shirt M",
                    CatalogId = "catalog1",
                }),
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-L",
                    Code = "SHIRT-L",
                    Name = "Shirt L",
                    CatalogId = "catalog1",
                }),
            };

            // Setup mock to return products when requested
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    var products = new Dictionary<string, CartProduct>();

                    if (productPairs.Any(x => x.ProductId == "shirt-size-M"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[0].Id, "USD"), cartProducts[0]);
                    }

                    if (productPairs.Any(x => x.ProductId == "shirt-size-L"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[1].Id, "USD"), cartProducts[1]);
                    }

                    return products;
                });

            // Act
            await cartAggregate.AddConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(2);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 2);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-L" && ci.Quantity == 3);
        }

        [Fact]
        public async Task AddConfigurationItemsAsync_ValidationFails_ShouldNotModifyOriginalLineItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var originalItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-1", Type = "Product", ProductId = "existing-product" }
            };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = originalItems,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurationSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "section-2",
                    Type = "Text",
                    CustomText = "test text",
                }
            };

            _configurationItemValidatorMock
                .Setup(x => x.ValidateAsync(It.IsAny<LineItem>(), CancellationToken.None))
                .ReturnsAsync(new ValidationResult(
                    [new ValidationFailure("ConfigurationItems", "Invalid configuration")]));

            // Act
            await cartAggregate.AddConfigurationItemsAsync(lineItem.Id, configurationSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().NotBeEmpty();
            lineItem.ConfigurationItems.Should().BeSameAs(originalItems, "original list reference must not change on validation failure");
            lineItem.ConfigurationItems.Should().HaveCount(1);
        }

        [Fact]
        public async Task AddConfigurationItemsAsync_ValidationPasses_ShouldCommitClonedConfigurationItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var originalItems = new List<ConfigurationItem>();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = originalItems,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurationSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "section-1",
                    Type = "Text",
                    CustomText = "hello",
                }
            };

            // Default validator mock returns valid (empty ValidationResult)

            // Act
            await cartAggregate.AddConfigurationItemsAsync(lineItem.Id, configurationSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().BeEmpty();
            lineItem.ConfigurationItems.Should().NotBeSameAs(originalItems, "ConfigurationItems should be replaced with clone's list");
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.First().CustomText.Should().Be("hello");
        }

        #endregion AddConfigurationItemsAsync

        #region UpdateConfigurationItemQuantityAsync

        [Fact]
        public async Task UpdateConfigurationItemQuantityAsync_ShouldUpdateQuantity()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 2,
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-M",
                Code = "SHIRT-M",
                Name = "Shirt Size M",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            // Setup mock to return product when requested
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-M") ? products : [];
                });

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 5 },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.Should().Contain(x => x.ProductId == "shirt-size-M" && x.Quantity == 5);
        }

        [Fact]
        public async Task UpdateConfigurationItemQuantityAsync_ItemNotFound_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "non-existent", Quantity = 5 },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            // Now it attempts to create a new item, so the error is "product unavailable" instead of "item not found"
            cartAggregate.OperationValidationErrors.Should().Contain(e => e.ErrorCode == "CART_PRODUCT_UNAVAILABLE");
        }

        #endregion UpdateConfigurationItemQuantityAsync

        #region UpdateConfigurationItemsAsync

        [Fact]
        public async Task UpdateConfigurationItemsAsync_ShouldUpdateMultipleItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItems = new List<ConfigurationItem>
            {
                new()
                {
                    Id = "config-1",
                    ProductId = "shirt-size-M",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 2,
                },
                new()
                {
                    Id = "config-2",
                    ProductId = "shirt-size-L",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 3,
                },
                new()
                {
                    Id = "config-3",
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = "Old text",
                },
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = configItems,
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var cartProducts = new[]
            {
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-M",
                    Code = "SHIRT-M",
                    Name = "Shirt M",
                    CatalogId = "catalog1",
                }),
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-L",
                    Code = "SHIRT-L",
                    Name = "Shirt L",
                    CatalogId = "catalog1",
                }),
            };

            // Setup mock to return products when requested
            _cartProductServiceMock
                 .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                 .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                 {
                     var products = new Dictionary<string, CartProduct>();

                     if (productPairs.Any(x => x.ProductId == "shirt-size-M"))
                     {
                         products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[0].Id, "USD"), cartProducts[0]);
                     }

                     if (productPairs.Any(x => x.ProductId == "shirt-size-L"))
                     {
                         products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[1].Id, "USD"), cartProducts[1]);
                     }

                     return products;
                 });

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 10, SelectedForCheckout = false },
                },
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-L", Quantity = 15, SelectedForCheckout = false },
                },
                new()
                {
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = "Updated text",
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(3);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 10 && !ci.SelectedForCheckout);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-L" && ci.Quantity == 15 && !ci.SelectedForCheckout);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.Type == "Text" && ci.CustomText == "Updated text");
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_LineItemNotFound_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 5, SelectedForCheckout = false },
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync("non-existent-line-item", configSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().Contain(e => e.ErrorCode == "CONFIGURED_LINE_ITEM_NOT_FOUND");
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_ItemNotFound_ShouldCreateNewItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-M",
                Code = "SHIRT-M",
                Name = "Shirt Size M",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Setup mock to return product
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-M") ? products : [];
                });

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 5, SelectedForCheckout = false },
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 5 && !ci.SelectedForCheckout);
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_DefaultSelectedForCheckout_ShouldBeTrue()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var cartProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-M",
                Code = "SHIRT-M",
                Name = "Shirt Size M",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(cartProduct.Id, "USD"), cartProduct }
            };

            // Setup mock to return product
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-M") ? products : [];
                });

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 5 },
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 5 && ci.SelectedForCheckout);
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_Text_ShouldUpdateCustomText()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItems = new List<ConfigurationItem>
            {
                new()
                {
                    Id = "config-1",
                    SectionId = "text-section-1",
                    Type = "Text",
                    CustomText = "Old text 1",
                },
                new()
                {
                    Id = "config-2",
                    SectionId = "text-section-2",
                    Type = "Text",
                    CustomText = "Old text 2",
                },
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = configItems,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "text-section-1",
                    Type = "Text",
                    CustomText = "Updated text 1",
                },
                new()
                {
                    SectionId = "text-section-2",
                    Type = "Text",
                    CustomText = "Updated text 2",
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(2);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.SectionId == "text-section-1" && ci.CustomText == "Updated text 1");
            lineItem.ConfigurationItems.Should().Contain(ci => ci.SectionId == "text-section-2" && ci.CustomText == "Updated text 2");
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_File_ShouldReplaceFiles()
        {
            // Arrange
            // Setup file upload service BEFORE creating aggregate
            var files = new List<File>
            {
                new()
                {
                    Id = "new-file1-id",
                    PublicUrl = "/api/files/new-file1-id",
                    Name = "new-file1.jpg",
                    ContentType = "image/jpeg",
                    Size = 1024,
                    Scope = "product-configuration",
                    OwnerEntityId = null,
                    OwnerEntityType = null
                },
                new()
                {
                    Id = "new-file2-id",
                    PublicUrl = "/api/files/new-file2-id",
                    Name = "new-file2.jpg",
                    ContentType = "image/jpeg",
                    Size = 2048,
                    Scope = "product-configuration",
                    OwnerEntityId = null,
                    OwnerEntityType = null
                }
            };
            _fileUploadService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync((IList<string> ids, string rg, bool c) => files)
                .Verifiable();

            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem
            {
                Id = "config-1",
                SectionId = "file-section",
                Type = "File",
                Files = new List<ConfigurationItemFile>
                {
                    new() { Url = "/api/files/old-file1-id" },
                    new() { Url = "/api/files/old-file2-id" },
                },
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "file-section",
                    Type = "File",
                    FileUrls = new List<string> { "/api/files/new-file1-id", "/api/files/new-file2-id" },
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            var updatedItem = lineItem.ConfigurationItems.First();
            updatedItem.Files.Should().HaveCount(2);
            updatedItem.Files.Select(x => x.Url).Should().Contain("/api/files/new-file1-id");
            updatedItem.Files.Select(x => x.Url).Should().Contain("/api/files/new-file2-id");
            updatedItem.Files.Select(x => x.Url).Should().NotContain("/api/files/old-file1-id");
            updatedItem.Files.Select(x => x.Url).Should().NotContain("/api/files/old-file2-id");
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_InvalidInput_ShouldAddValidationErrors()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "product-section",
                    Type = "Product",
                    Option = new ConfigurableProductOption { ProductId = null, Quantity = 1 }, // Invalid: missing ProductId
                },
                new()
                {
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = null, // Invalid: missing CustomText
                },
                new()
                {
                    SectionId = "file-section",
                    Type = "File",
                    FileUrls = new List<string>(), // Invalid: empty FileUrls
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().HaveCountGreaterThan(0);
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_CreateNewItems_ShouldAddAllTypes()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var cartProducts = new[]
            {
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-M",
                    Code = "SHIRT-M",
                    Name = "Shirt M",
                    CatalogId = "catalog1",
                }),
                new CartProduct(new CatalogProduct
                {
                    Id = "color-blue",
                    Code = "BLUE",
                    Name = "Blue",
                    CatalogId = "catalog1",
                }),
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    var products = new Dictionary<string, CartProduct>();

                    if (productPairs.Any(x => x.ProductId == "shirt-size-M"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[0].Id, "USD"), cartProducts[0]);
                    }

                    if (productPairs.Any(x => x.ProductId == "color-blue"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[1].Id, "USD"), cartProducts[1]);
                    }

                    return products;
                });

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 3, SelectedForCheckout = false },
                },
                new()
                {
                    SectionId = "color",
                    Type = "Product",
                    Option = new ConfigurableProductOption { ProductId = "color-blue", Quantity = 1, SelectedForCheckout = false },
                },
                new()
                {
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = "New custom text",
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(3);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 3 && ci.Type == "Variation" && !ci.SelectedForCheckout);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "color-blue" && ci.Quantity == 1 && ci.Type == "Product" && !ci.SelectedForCheckout);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.CustomText == "New custom text" && ci.Type == "Text");
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_MixedUpdateAndCreate_ShouldUpdateExistingAndCreateNew()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItems = new List<ConfigurationItem>
            {
                new()
                {
                    Id = "config-1",
                    ProductId = "shirt-size-M",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 2,
                },
                new()
                {
                    Id = "config-2",
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = "Old text",
                },
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = existingConfigItems,
                Currency = "USD",
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var cartProducts = new[]
            {
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-M",
                    Code = "SHIRT-M",
                    Name = "Shirt M",
                    CatalogId = "catalog1",
                }),
                new CartProduct(new CatalogProduct
                {
                    Id = "shirt-size-L",
                    Code = "SHIRT-L",
                    Name = "Shirt L",
                    CatalogId = "catalog1",
                }),
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    var products = new Dictionary<string, CartProduct>();

                    if (productPairs.Any(x => x.ProductId == "shirt-size-M"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[0].Id, "USD"), cartProducts[0]);
                    }

                    if (productPairs.Any(x => x.ProductId == "shirt-size-L"))
                    {
                        products.Add(CartAggregate.FormatGetCartProductKey(cartProducts[1].Id, "USD"), cartProducts[1]);
                    }

                    return products;
                });

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 10, SelectedForCheckout = false }, // Update existing
                },
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-L", Quantity = 5, SelectedForCheckout = false }, // Create new
                },
                new()
                {
                    SectionId = "text-section",
                    Type = "Text",
                    CustomText = "Updated text", // Update existing
                },
            };

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(3);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-M" && ci.Quantity == 10 && !ci.SelectedForCheckout); // Updated
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-L" && ci.Quantity == 5 && !ci.SelectedForCheckout); // Created
            lineItem.ConfigurationItems.Should().Contain(ci => ci.Type == "Text" && ci.CustomText == "Updated text"); // Updated
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_ValidationFails_ShouldNotModifyOriginalAndNotDeleteFiles()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>
                {
                    new()
                    {
                        SectionId = "section-1",
                        Type = "File",
                        Files = [new ConfigurationItemFile { Url = "/api/files/old-file-id" }],
                    }
                },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurationSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "section-1",
                    Type = "File",
                    FileUrls = ["/api/files/new-file-id"],
                }
            };

            _configurationItemValidatorMock
                .Setup(x => x.ValidateAsync(It.IsAny<LineItem>(), CancellationToken.None))
                .ReturnsAsync(new ValidationResult(
                    [new ValidationFailure("ConfigurationItems", "Invalid configuration")]));

            // Act
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, configurationSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().NotBeEmpty();
            lineItem.ConfigurationItems.First().Files.Should().HaveCount(1);
            lineItem.ConfigurationItems.First().Files.First().Url.Should().Be("/api/files/old-file-id");
            // DeleteAsync should not have been called (deferred deletion skipped on validation failure)
            _fileUploadService.Verify(x => x.DeleteAsync(It.IsAny<IList<string>>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public async Task UpdateConfigurationItemsAsync_WithSectionName_StampsSectionNameOnUpdatedItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 2,
                SectionName = "Size",
            };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { existingConfigItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey("configurable-product", null)] = new CartProduct(new CatalogProduct { Id = "configurable-product", Code = "CONF-PROD" });

            var cartProduct = new CartProduct(new CatalogProduct { Id = "shirt-size-M", Code = "SHIRT-M", Name = "Shirt Size M" });

            // Update path with an enriched section (renamed in catalog) carrying a fresh SectionName.
            // Same Type + SectionId + ProductId as the existing item, so it updates in place rather than adding a new one.
            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                SectionName = "Garment Size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1, SelectedForCheckout = true },
            };

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string, string)>>()))
                .ReturnsAsync((CartAggregate agg, IList<(string CurrencyCode, string ProductId)> pairs) =>
                    pairs.Where(p => p.ProductId == "shirt-size-M")
                        .ToDictionary(p => agg.GetCartProductKey(p.ProductId, p.CurrencyCode), _ => cartProduct));

            // Act — bulk array update entrypoint
            await cartAggregate.UpdateConfigurationItemsAsync(lineItem.Id, [configSection]);

            // Assert
            lineItem.ConfigurationItems.Single().SectionName.Should().Be("Garment Size",
                "the bulk update path must stamp the enriched SectionName onto the matched ConfigurationItem");
        }

        #endregion UpdateConfigurationItemsAsync

        #region UpdateConfiguredLineItemAsync

        [Fact]
        public async Task UpdateConfiguredLineItemAsync_ValidConfiguration_ReplacesItemsCarryingSectionName()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existing = new LineItem
            {
                Id = "line-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>
                {
                    new() { SectionId = "size", Type = "Variation", ProductId = "old", SectionName = "Size" },
                },
            };
            cartAggregate.Cart.Items.Add(existing);

            // The replacement item already carries SectionName (built upstream via CreateConfiguredLineItemHandler)
            var configuredItem = new LineItem
            {
                ProductId = "configurable-product",
                ConfigurationItems = new List<ConfigurationItem>
                {
                    new() { SectionId = "size", Type = "Variation", ProductId = "new", SectionName = "Size" },
                },
            };

            // Act
            await cartAggregate.UpdateConfiguredLineItemAsync("line-1", configuredItem);

            // Assert
            existing.ConfigurationItems.Single().ProductId.Should().Be("new");
            existing.ConfigurationItems.Single().SectionName.Should().Be("Size",
                "a valid replacement carries the upstream-stamped SectionName onto the line item");
        }

        [Fact]
        public async Task UpdateConfiguredLineItemAsync_InvalidConfiguration_DoesNotReplaceOrWipeSectionName()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var originalItems = new List<ConfigurationItem>
            {
                new() { SectionId = "size", Type = "Variation", ProductId = "old", SectionName = "Size" },
            };
            var existing = new LineItem
            {
                Id = "line-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = originalItems,
            };
            cartAggregate.Cart.Items.Add(existing);

            // Section absent from the catalog → validator rejects (ConfigurationSectionNotFound)
            _configurationItemValidatorMock
                .Setup(x => x.ValidateAsync(It.IsAny<LineItem>(), CancellationToken.None))
                .ReturnsAsync(new ValidationResult([new ValidationFailure("ConfigurationItems", "Section not found")]));

            var configuredItem = new LineItem
            {
                ProductId = "configurable-product",
                ConfigurationItems = new List<ConfigurationItem>
                {
                    new() { SectionId = "unknown", Type = "Variation", ProductId = "x", SectionName = null },
                },
            };

            // Act
            await cartAggregate.UpdateConfiguredLineItemAsync("line-1", configuredItem);

            // Assert
            existing.ConfigurationItems.Should().BeSameAs(originalItems,
                "a rejected configuration must not replace the persisted ConfigurationItems");
            existing.ConfigurationItems.Single().SectionName.Should().Be("Size",
                "the persisted SectionName must survive a rejected update — the validator gate prevents an empty-name overwrite");
        }

        #endregion UpdateConfiguredLineItemAsync

        #region RemoveConfigurationItemAsync

        [Fact]
        public async Task RemoveConfigurationItemAsync_ShouldRemoveItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 2,
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1 },
            };

            // Act
            await cartAggregate.RemoveConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().BeEmpty();
        }

        [Fact]
        public async Task RemoveConfigurationItemAsync_ItemNotFound_ShouldBeIdempotent()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "non-existent", Quantity = 1 },
            };

            // Act
            await cartAggregate.RemoveConfigurationItemAsync(lineItem.Id, configSection);

            // Assert - no error, delete is idempotent
            cartAggregate.OperationValidationErrors.Should().BeEmpty();
            lineItem.ConfigurationItems.Should().BeEmpty();
        }

        #endregion RemoveConfigurationItemAsync

        #region RemoveConfigurationItemsAsync

        [Fact]
        public async Task RemoveConfigurationItemsAsync_ShouldRemoveMultipleItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItems = new List<ConfigurationItem>
            {
                new()
                {
                    Id = "config-1",
                    ProductId = "shirt-size-M",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 2,
                },
                new()
                {
                    Id = "config-2",
                    ProductId = "shirt-size-L",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 3,
                },
                new()
                {
                    Id = "config-3",
                    ProductId = "shirt-size-XL",
                    SectionId = "size",
                    Type = "Variation",
                    Quantity = 1,
                },
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = configItems,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1 },
                },
                new()
                {
                    SectionId = "size",
                    Type = "Variation",
                    Option = new ConfigurableProductOption { ProductId = "shirt-size-L", Quantity = 1 },
                },
            };

            var remainingProduct = new CartProduct(new CatalogProduct
            {
                Id = "shirt-size-XL",
                Code = "SHIRT-XL",
                Name = "Shirt XL",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });
            var products = new Dictionary<string, CartProduct>
            {
                { CartAggregate.FormatGetCartProductKey(remainingProduct.Id, "USD"), remainingProduct }
            };

            // Setup mock to return remaining products after removal
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync((CartAggregate _, IList<(string CurrencyCode, string ProductId)> productPairs) =>
                {
                    return productPairs.Any(x => x.ProductId == "shirt-size-XL") ? products : [];
                });

            // Act
            await cartAggregate.RemoveConfigurationItemsAsync(lineItem.Id, configSections);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.Should().Contain(ci => ci.ProductId == "shirt-size-XL");
        }

        [Fact]
        public async Task RemoveConfigurationItemsAsync_RemoveSameItemTwice_ShouldBeIdempotent()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem
            {
                Id = "config-1",
                ProductId = "shirt-size-M",
                SectionId = "size",
                Type = "Variation",
                Quantity = 2,
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurableProduct = new CartProduct(new CatalogProduct
            {
                Id = "configurable-product",
                Code = "CONF-PROD",
                Name = "Configurable Product",
                CatalogId = "catalog1",
                CategoryId = "category1",
            });

            // Add configurable product to CartProducts
            cartAggregate.CartProducts[cartAggregate.GetCartProductKey(lineItem)] = configurableProduct;

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1 },
            };

            // Act - remove the same item twice
            await cartAggregate.RemoveConfigurationItemAsync(lineItem.Id, configSection);
            await cartAggregate.RemoveConfigurationItemAsync(lineItem.Id, configSection);

            // Assert - no errors, second remove is idempotent
            cartAggregate.OperationValidationErrors.Should().BeEmpty();
            lineItem.ConfigurationItems.Should().BeEmpty();
        }

        [Fact]
        public async Task RemoveConfigurationItemsAsync_ValidationFails_ShouldNotRemoveItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var originalItems = new List<ConfigurationItem>
            {
                new() { SectionId = "section-1", Type = "Text", CustomText = "keep me" }
            };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = originalItems,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configurationSections = new List<ProductConfigurationSection>
            {
                new()
                {
                    SectionId = "section-1",
                    Type = "Text",
                }
            };

            _configurationItemValidatorMock
                .Setup(x => x.ValidateAsync(It.IsAny<LineItem>(), CancellationToken.None))
                .ReturnsAsync(new ValidationResult(
                    [new ValidationFailure("ConfigurationItems", "Required section missing")]));

            // Act
            await cartAggregate.RemoveConfigurationItemsAsync(lineItem.Id, configurationSections);

            // Assert
            cartAggregate.OperationValidationErrors.Should().NotBeEmpty();
            lineItem.ConfigurationItems.Should().BeSameAs(originalItems, "original list reference must not change on validation failure");
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.First().CustomText.Should().Be("keep me");
        }

        #endregion RemoveConfigurationItemsAsync

        #region ConfigurationItem Validation

        [Fact]
        public async Task AddConfigurationItemAsync_LineItemNotConfigured_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "simple-product",
                IsConfigured = false,
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "shirt-size-M", Quantity = 1 },
            };

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            cartAggregate.OperationValidationErrors.Should().Contain(e => e.ErrorCode == "CONFIGURED_LINE_ITEM_NOT_FOUND");
        }

        [Fact]
        public async Task AddConfigurationItemAsync_ProductNotAvailable_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "size",
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = "unavailable-product", Quantity = 1 },
            };

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            cartAggregate.OperationValidationErrors.Should().Contain(e => e.ErrorCode == "CART_PRODUCT_UNAVAILABLE");
        }

        [Fact]
        public async Task AddConfigurationItemAsync_Text_ShouldAddCustomText()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "custom-text-section",
                Type = "Text",
                CustomText = "Personalized message",
            };

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            var addedItem = lineItem.ConfigurationItems.First();
            addedItem.Type.Should().Be("Text");
            addedItem.CustomText.Should().Be("Personalized message");
            addedItem.SectionId.Should().Be("custom-text-section");
        }

        [Fact]
        public async Task AddConfigurationItemAsync_File_ShouldAddFiles()
        {
            // Arrange
            // Setup file upload service BEFORE creating aggregate (without owner to pass OwnerIsEmpty() check)
            var files = new List<File>
            {
                new()
                {
                    Id = "file1-id",
                    PublicUrl = "/api/files/file1-id",
                    Name = "file1.jpg",
                    ContentType = "image/jpeg",
                    Size = 1024,
                    Scope = "product-configuration",
                    OwnerEntityId = null,
                    OwnerEntityType = null
                },
                new()
                {
                    Id = "file2-id",
                    PublicUrl = "/api/files/file2-id",
                    Name = "file2.jpg",
                    ContentType = "image/jpeg",
                    Size = 2048,
                    Scope = "product-configuration",
                    OwnerEntityId = null,
                    OwnerEntityType = null
                }
            };
            _fileUploadService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync((IList<string> ids, string rg, bool c) => files)
                .Verifiable();

            var cartAggregate = GetValidCartAggregate();
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem>(),
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "file-section",
                Type = "File",
                FileUrls = new List<string> { "/api/files/file1-id", "/api/files/file2-id" },
            };

            // Act
            await cartAggregate.AddConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            var addedItem = lineItem.ConfigurationItems.First();
            addedItem.Type.Should().Be("File");
            addedItem.Files.Should().HaveCount(2);
            addedItem.Files.Select(f => f.Url).Should().Contain("/api/files/file1-id");
            addedItem.Files.Select(f => f.Url).Should().Contain("/api/files/file2-id");
        }

        [Fact]
        public async Task UpdateConfigurationItemQuantityAsync_Text_ShouldUpdateCustomText()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var existingConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                SectionId = "text-section",
                Type = "Text",
                CustomText = "Old text",
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { existingConfigItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "text-section",
                Type = "Text",
                CustomText = "Updated text",
            };

            // Act
            await cartAggregate.UpdateConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().HaveCount(1);
            lineItem.ConfigurationItems.Should().Contain(x => x.SectionId == "text-section" && x.CustomText == "Updated text");
        }

        [Fact]
        public async Task RemoveConfigurationItemAsync_Text_ShouldRemoveItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var textConfigItem = new ConfigurationItem
            {
                Id = "config-1",
                SectionId = "text-section",
                Type = "Text",
                CustomText = "Some text",
            };

            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { textConfigItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var configSection = new ProductConfigurationSection
            {
                SectionId = "text-section",
                Type = "Text",
            };

            // Act
            await cartAggregate.RemoveConfigurationItemAsync(lineItem.Id, configSection);

            // Assert
            lineItem.ConfigurationItems.Should().BeEmpty();
        }

        #endregion ConfigurationItem Validation

        #region ChangeConfigurationItemSelected

        private static ProductConfigurationSection VariationSectionRef(string sectionId, string productId)
        {
            return new ProductConfigurationSection
            {
                SectionId = sectionId,
                Type = "Variation",
                Option = new ConfigurableProductOption { ProductId = productId },
            };
        }

        [Fact]
        public async Task ChangeConfigurationItemSelectedAsync_NullLineItemId_ShouldThrow()
        {
            var cartAggregate = GetValidCartAggregate();

            var action = async () => await cartAggregate.ChangeConfigurationItemSelectedAsync(null, VariationSectionRef("section-1", "p1"), true);

            await action.Should().ThrowExactlyAsync<ArgumentNullException>();
        }

        [Fact]
        public async Task ChangeConfigurationItemSelectedAsync_NullConfigurationSection_ShouldThrow()
        {
            var cartAggregate = GetValidCartAggregate();

            var action = async () => await cartAggregate.ChangeConfigurationItemSelectedAsync("line-item-1", null, true);

            await action.Should().ThrowExactlyAsync<ArgumentNullException>();
        }

        [Fact]
        public async Task ChangeConfigurationItemSelectedAsync_ShouldFlipFlag_OnMatchingConfigItem()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem { Id = "config-1", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            // Act
            await cartAggregate.ChangeConfigurationItemSelectedAsync(lineItem.Id, VariationSectionRef("size", "p1"), false);

            // Assert
            configItem.SelectedForCheckout.Should().BeFalse();
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(cartAggregate, It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Once);
        }

        [Fact]
        public async Task ChangeConfigurationItemSelectedAsync_ShouldFlipFlag_OnTextSection()
        {
            // Arrange — Text/File configurationSections are unique by (Type, SectionId); Option.ProductId is irrelevant.
            var cartAggregate = GetValidCartAggregate();
            var textConfigItem = new ConfigurationItem { Id = "text-1", SectionId = "label", Type = "Text", CustomText = "hello", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { textConfigItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            var textSection = new ProductConfigurationSection { SectionId = "label", Type = "Text" };

            // Act
            await cartAggregate.ChangeConfigurationItemSelectedAsync(lineItem.Id, textSection, false);

            // Assert
            textConfigItem.SelectedForCheckout.Should().BeFalse();
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_ShouldFlipFlagsForMatching_LeavingOthersUnchanged()
        {
            // Arrange — three Variation items in one section, discriminated by ProductId.
            var cartAggregate = GetValidCartAggregate();
            var configA = new ConfigurationItem { Id = "config-a", SectionId = "size", Type = "Variation", ProductId = "pa", SelectedForCheckout = true };
            var configB = new ConfigurationItem { Id = "config-b", SectionId = "size", Type = "Variation", ProductId = "pb", SelectedForCheckout = true };
            var configC = new ConfigurationItem { Id = "config-c", SectionId = "size", Type = "Variation", ProductId = "pc", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configA, configB, configC },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            // Act
            await cartAggregate.ChangeConfigurationItemsSelectedAsync(
                lineItem.Id,
                [VariationSectionRef("size", "pa"), VariationSectionRef("size", "pc")],
                false);

            // Assert
            configA.SelectedForCheckout.Should().BeFalse();
            configB.SelectedForCheckout.Should().BeTrue("pb was not in the selection list");
            configC.SelectedForCheckout.Should().BeFalse();
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_OtherLineItemConfigItems_AreUntouched()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configInTarget = new ConfigurationItem { Id = "config-1", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = true };
            var configInOther = new ConfigurationItem { Id = "config-2", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = true };
            cartAggregate.Cart.Items.Add(new LineItem
            {
                Id = "target-line",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configInTarget },
            });
            cartAggregate.Cart.Items.Add(new LineItem
            {
                Id = "other-line",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configInOther },
            });

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            // Act — section ref matches both lineItems' configItems, but lineItemId scopes the lookup.
            await cartAggregate.ChangeConfigurationItemsSelectedAsync("target-line", [VariationSectionRef("size", "p1")], false);

            // Assert
            configInTarget.SelectedForCheckout.Should().BeFalse();
            configInOther.SelectedForCheckout.Should().BeTrue("the other lineItem's configItem must not be touched");
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_LineItemNotFound_ShouldAddValidationError_AndNotReprice()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();

            // Act
            await cartAggregate.ChangeConfigurationItemsSelectedAsync("missing-line-item", [VariationSectionRef("size", "p1")], false);

            // Assert
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "CONFIGURED_LINE_ITEM_NOT_FOUND");
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_NoChange_ShouldNotReprice()
        {
            // Arrange — config item already at desired state.
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem { Id = "config-1", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = false };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            // Act
            await cartAggregate.ChangeConfigurationItemsSelectedAsync(lineItem.Id, [VariationSectionRef("size", "p1")], false);

            // Assert
            configItem.SelectedForCheckout.Should().BeFalse();
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_UnmatchedSection_ShouldNoOp()
        {
            // Arrange — section ref points at a non-existent (sectionId, productId).
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem { Id = "config-1", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            // Act
            await cartAggregate.ChangeConfigurationItemsSelectedAsync(lineItem.Id, [VariationSectionRef("size", "non-existent")], false);

            // Assert
            configItem.SelectedForCheckout.Should().BeTrue("no item matched, nothing should change");
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        [Fact]
        public async Task ChangeConfigurationItemsSelectedAsync_EmptySectionList_ShouldNoOp()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configItem = new ConfigurationItem { Id = "config-1", SectionId = "size", Type = "Variation", ProductId = "p1", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configItem },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            // Act
            await cartAggregate.ChangeConfigurationItemsSelectedAsync(lineItem.Id, [], false);

            // Assert
            configItem.SelectedForCheckout.Should().BeTrue("empty section list must not flip anything");
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        [Fact]
        public async Task ChangeAllConfigurationItemsSelectedAsync_ShouldFlipAllConfigItems()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configA = new ConfigurationItem { Id = "config-a", ProductId = "pa", SelectedForCheckout = true };
            var configB = new ConfigurationItem { Id = "config-b", ProductId = "pb", SelectedForCheckout = true };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configA, configB },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            // Act
            await cartAggregate.ChangeAllConfigurationItemsSelectedAsync(lineItem.Id, false);

            // Assert
            configA.SelectedForCheckout.Should().BeFalse();
            configB.SelectedForCheckout.Should().BeFalse();
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(cartAggregate, It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Once);
        }

        [Fact]
        public async Task ChangeAllConfigurationItemsSelectedAsync_LineItemNotFound_ShouldAddValidationError()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();

            // Act
            await cartAggregate.ChangeAllConfigurationItemsSelectedAsync("missing-line-item", false);

            // Assert
            cartAggregate.OperationValidationErrors.Should().Contain(x => x.ErrorCode == "CONFIGURED_LINE_ITEM_NOT_FOUND");
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        [Fact]
        public async Task ChangeAllConfigurationItemsSelectedAsync_AlreadyAtDesiredState_ShouldNotReprice()
        {
            // Arrange
            var cartAggregate = GetValidCartAggregate();
            var configA = new ConfigurationItem { Id = "config-a", ProductId = "pa", SelectedForCheckout = false };
            var configB = new ConfigurationItem { Id = "config-b", ProductId = "pb", SelectedForCheckout = false };
            var lineItem = new LineItem
            {
                Id = "line-item-1",
                ProductId = "configurable-product",
                IsConfigured = true,
                ConfigurationItems = new List<ConfigurationItem> { configA, configB },
            };
            cartAggregate.Cart.Items.Add(lineItem);

            // Act
            await cartAggregate.ChangeAllConfigurationItemsSelectedAsync(lineItem.Id, false);

            // Assert
            _cartProductServiceMock.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Never);
        }

        #endregion ChangeConfigurationItemSelected
    }
}
