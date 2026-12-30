using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model.Configuration;
using VirtoCommerce.CatalogModule.Core.Model.Search;
using VirtoCommerce.CatalogModule.Core.Search;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.MarketingModule.Core.Model.Promotions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.PricingModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Queries;
using VirtoCommerce.XCart.Tests.Helpers;
using Xunit;
using XCartSetting = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Tests.Handlers
{
    public class GetPricesSumQueryHandlerTests : XCartMoqHelper
    {
        private const string ProductId = "prod-1";

        private readonly Mock<ICartAggregateRepository> _cartAggregateRepositoryMock = new();
        private readonly Mock<IProductConfigurationSearchService> _configSearchServiceMock = new();

        public GetPricesSumQueryHandlerTests()
        {
            _mapperMock
                .Setup(x => x.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cartProduct, _) => new LineItem { ProductId = cartProduct.Id });

            _configSearchServiceMock
                .Setup(x => x.SearchAsync(It.IsAny<ProductConfigurationSearchCriteria>(), It.IsAny<bool>()))
                .ReturnsAsync(new ProductConfigurationSearchResult());
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_PricesTheQuantityAtItsTier()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            var tempCart = SetupTempCart(currency);

            ShoppingCart pricedCart = null;
            _cartAggregateRepositoryMock
                .Setup(x => x.GetCartForShoppingCartAsync(It.IsAny<ShoppingCart>(), It.IsAny<string>()))
                .Callback((ShoppingCart cart, string _) => pricedCart = cart)
                .ReturnsAsync(tempCart);

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10));

            // Assert
            pricedCart.CustomerId.Should().Be("caller-user");
            result.Total.Should().Be(80m);
            result.ValidationErrors.Should().BeEmpty();
            var item = result.Items.Should().ContainSingle().Subject;
            item.ProductId.Should().Be(ProductId);
            item.Quantity.Should().Be(10);
            item.ListPrice.Should().Be(8m);
            item.ExtendedPrice.Should().Be(80m);
            item.Currency.Should().Be(currency);
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_TaxedProduct_ExtendedPriceTotalLeavesTheTaxOut()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            SetupTempCart(currency);
            _mapperMock
                .Setup(x => x.ToLineItem(It.IsAny<CartProduct>(), It.IsAny<CartMappingContext>()))
                .Returns<CartProduct, CartMappingContext>((cartProduct, _) => new LineItem { ProductId = cartProduct.Id, TaxPercentRate = 0.2m });

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10));

            // Assert
            result.Total.Should().Be(96m);
            result.ExtendedPriceTotal.Should().Be(80m);
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_DiscountedLineAndOrder_ExtendedPriceTotalSubtractsOnlyTheLineDiscount()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            SetupTempCart(currency);
            _marketingPromoEvaluatorMock
                .Setup(x => x.EvaluatePromotionAsync(It.IsAny<PromotionEvaluationContext>()))
                .ReturnsAsync(new PromotionResult
                {
                    Rewards =
                    {
                        new CatalogItemAmountReward { IsValid = true, ProductId = ProductId, AmountType = RewardAmountType.Absolute, Amount = 1m },
                        new CartSubtotalReward { IsValid = true, AmountType = RewardAmountType.Absolute, Amount = 5m },
                    },
                });

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10));

            // Assert
            result.ExtendedPriceTotal.Should().Be(70m);
            result.Total.Should().Be(65m);
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_StoreUnselectsNewItems_StillTotalsAndEvaluatesPromotions()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            var tempCart = SetupTempCart(currency);
            var store = new Store { Settings = [new ObjectSettingEntry(XCartSetting.IsSelectedForCheckout) { Value = false }] };
            tempCart.GrabCart(tempCart.Cart, store, GetMember(), currency);

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10));

            // Assert
            result.Total.Should().Be(80m);
            _marketingPromoEvaluatorMock.Verify(x => x.EvaluatePromotionAsync(It.IsAny<PromotionEvaluationContext>()), Times.Once());
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_ProductsTheCartRefuses_AreNotPricedAndReturnErrors()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency, isBuyable: false));
            SetupTempCart(currency);

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10), new NewCartItem("unknown-product", 1));

            // Assert
            result.Total.Should().Be(0m);
            result.Items.Should().BeEmpty();
            result.ValidationErrors.Select(x => x.ObjectId).Should().BeEquivalentTo(ProductId, "unknown-product");
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_ConfigurableProducts_AreNotPricedAndReturnErrors()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            SetupTempCart(currency);
            _configSearchServiceMock
                .Setup(x => x.SearchAsync(It.IsAny<ProductConfigurationSearchCriteria>(), It.IsAny<bool>()))
                .ReturnsAsync(new ProductConfigurationSearchResult { Results = [new ProductConfiguration { ProductId = ProductId, IsActive = true }], TotalCount = 1 });

            // Act
            var result = await Handle(new NewCartItem(ProductId, 10));

            // Assert
            result.Total.Should().Be(0m);
            result.Items.Should().BeEmpty();
            var error = result.ValidationErrors.Should().ContainSingle().Subject;
            error.ObjectId.Should().Be(ProductId);
            error.ErrorCode.Should().Be("CART_PRODUCT_CONFIGURATION_REQUIRED");
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_ConfigurableAndPlainProducts_PricesOnlyThePlainProduct()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency));
            SetupTempCart(currency);
            _configSearchServiceMock
                .Setup(x => x.SearchAsync(It.IsAny<ProductConfigurationSearchCriteria>(), It.IsAny<bool>()))
                .ReturnsAsync(new ProductConfigurationSearchResult { Results = [new ProductConfiguration { ProductId = "configurable-product", IsActive = true }], TotalCount = 1 });

            // Act
            var result = await Handle(new NewCartItem("configurable-product", 1), new NewCartItem(ProductId, 10));

            // Assert
            result.Total.Should().Be(80m);
            result.Items.Should().ContainSingle().Which.ProductId.Should().Be(ProductId);
            var error = result.ValidationErrors.Should().ContainSingle().Subject;
            error.ObjectId.Should().Be("configurable-product");
            error.ErrorCode.Should().Be("CART_PRODUCT_CONFIGURATION_REQUIRED");
        }

        [Fact]
        public async Task Handle_ProductsPricesSum_RepeatedProduct_ValidatesTheMergedQuantity()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency, maxQuantity: 10));
            SetupTempCart(currency);

            // Act
            var result = await Handle(new NewCartItem(ProductId, 6), new NewCartItem(ProductId, 6));

            // Assert
            result.Total.Should().Be(0m);
            result.Items.Should().BeEmpty();
            var error = result.ValidationErrors.Should().ContainSingle().Subject;
            error.ObjectId.Should().Be(ProductId);
            error.ErrorCode.Should().Be("PRODUCT_MAX_QTY");
        }

        [Fact]
        public async Task Handle_ProductsPricesSumWithoutItems_ReturnsZeroInTheRequestedCurrency()
        {
            // Arrange
            var currency = GetCurrency();
            SetupTempCart(currency);

            // Act
            var result = await Handle();

            // Assert
            result.Total.Should().Be(0m);
            result.Currency.Should().Be(currency);
            result.Items.Should().BeEmpty();
        }

        [Fact]
        public async Task Handle_PricesSum_PricesTheRequestedCartLinesEvenIfTheCartWouldRefuseThemNow()
        {
            // Arrange
            var currency = GetCurrency();
            SetupProducts(CreateProduct(currency, isBuyable: false));
            SetupTempCart(currency);

            var sourceCart = GetEmptyCart();
            sourceCart.CustomerId = "cart-owner";
            sourceCart.Items =
            [
                new LineItem { Id = "line-1", ProductId = ProductId, Quantity = 2 },
                new LineItem { Id = "line-2", ProductId = "not-requested", Quantity = 5 },
            ];
            _cartAggregateRepositoryMock
                .Setup(x => x.GetCartByIdAsync(sourceCart.Id, It.IsAny<string>()))
                .ReturnsAsync(GetValidCartAggregate(sourceCart, currency));

            var request = new GetPricesSumQuery { CartId = sourceCart.Id, StoreId = DEFAULT_STORE_ID, CurrencyCode = CURRENCY_CODE, LineItemIds = ["line-1"] };

            // Act
            var result = await CreateHandler().Handle(request, CancellationToken.None);

            // Assert
            result.Total.Should().Be(20m);
            result.ExtendedPriceTotal.Should().Be(20m);
            result.Items.Should().ContainSingle().Which.ProductId.Should().Be(ProductId);
            result.ValidationErrors.Should().Contain(x => x.ObjectId == ProductId);
        }

        private Task<ExpPricesSum> Handle(params NewCartItem[] items)
        {
            var request = new GetProductsPricesSumQuery
            {
                StoreId = DEFAULT_STORE_ID,
                UserId = "caller-user",
                CurrencyCode = CURRENCY_CODE,
                Items = items,
            };

            return CreateHandler().Handle(request, CancellationToken.None);
        }

        private GetPricesSumQueryHandler CreateHandler()
        {
            return new GetPricesSumQueryHandler(_cartAggregateRepositoryMock.Object, _configSearchServiceMock.Object);
        }

        private CartAggregate SetupTempCart(Currency currency)
        {
            var tempCart = GetValidCartAggregate(GetEmptyCart(), currency);

            _cartAggregateRepositoryMock
                .Setup(x => x.GetCartForShoppingCartAsync(It.IsAny<ShoppingCart>(), It.IsAny<string>()))
                .ReturnsAsync(tempCart);

            return tempCart;
        }

        private static ShoppingCart GetEmptyCart()
        {
            return new ShoppingCart
            {
                Id = "cart-1",
                StoreId = DEFAULT_STORE_ID,
                Currency = CURRENCY_CODE,
                LanguageCode = CULTURE_NAME,
                Items = [],
                Shipments = [],
                Payments = [],
                Discounts = [],
            };
        }

        private void SetupProducts(params CartProduct[] products)
        {
            _cartProductServiceMock
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string, string)>>()))
                .ReturnsAsync(products.ToDictionary(x => CartAggregate.FormatGetCartProductKey(x.Id, CURRENCY_CODE)));
        }

        private static CartProduct CreateProduct(Currency currency, bool isBuyable = true, int? maxQuantity = null)
        {
            var cartProduct = new CartProduct(new CatalogProduct { Id = ProductId, IsActive = true, IsBuyable = isBuyable, TrackInventory = false, MaxQuantity = maxQuantity });
            cartProduct.ApplyPrices(
            [
                new Price { ProductId = ProductId, PricelistId = "pricelist", List = 10m, MinQuantity = 1 },
                new Price { ProductId = ProductId, PricelistId = "pricelist", List = 8m, MinQuantity = 10 },
            ], currency);

            return cartProduct;
        }
    }
}
