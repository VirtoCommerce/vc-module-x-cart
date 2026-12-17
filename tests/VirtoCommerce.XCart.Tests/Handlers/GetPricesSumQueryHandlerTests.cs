using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Queries;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Handlers
{
    public class GetPricesSumQueryHandlerTests
    {
        private readonly Mock<ICartAggregateRepository> _cartAggregateRepositoryMock = new();

        [Fact]
        public async Task Handle_ProductsPricesSum_PricesTheItemsInANewCartOfTheCaller()
        {
            // Arrange
            var currency = new Currency { Code = "USD" };
            var pricedLine = new LineItem { ProductId = "prod-1", Quantity = 10, ListPrice = 25m, SalePrice = 20m, PlacedPrice = 18m, ExtendedPrice = 180m, ListTotal = 250m, IsDiscountAmountRounded = true };
            var cartAggregateMock = CreateCartAggregate(currency, new ShoppingCart { Items = [pricedLine], Total = 180m, DiscountAmount = 20m });

            ShoppingCart pricedCart = null;
            _cartAggregateRepositoryMock
                .Setup(x => x.GetCartForShoppingCartAsync(It.IsAny<ShoppingCart>(), It.IsAny<string>()))
                .Callback((ShoppingCart cart, string _) => pricedCart = cart)
                .ReturnsAsync(cartAggregateMock.Object);

            ICollection<NewCartItem> addedItems = null;
            cartAggregateMock
                .Setup(x => x.AddItemsAsync(It.IsAny<ICollection<NewCartItem>>()))
                .Callback((ICollection<NewCartItem> items) => addedItems = items)
                .ReturnsAsync(cartAggregateMock.Object);

            var request = new GetProductsPricesSumQuery
            {
                StoreId = "store-1",
                UserId = "caller-user",
                CurrencyCode = "USD",
                Items = [new NewCartItem("prod-1", 10)],
            };

            // Act
            var result = await new GetPricesSumQueryHandler(_cartAggregateRepositoryMock.Object).Handle(request, CancellationToken.None);

            // Assert
            pricedCart.CustomerId.Should().Be("caller-user");
            pricedCart.StoreId.Should().Be("store-1");
            pricedCart.Currency.Should().Be("USD");

            addedItems.Should().ContainSingle();
            addedItems.Single().ProductId.Should().Be("prod-1");
            addedItems.Single().Quantity.Should().Be(10);
            addedItems.Single().IgnoreValidationErrors.Should().BeTrue();
            cartAggregateMock.Verify(x => x.RecalculateAsync(), Times.Once());

            result.Total.Should().Be(180m);
            result.DiscountTotal.Should().Be(20m);
            result.Items.Should().ContainSingle();
            result.Items.Single().Should().BeEquivalentTo(new ExpPricesSumItem
            {
                ProductId = "prod-1",
                Quantity = 10,
                ListPrice = 25m,
                SalePrice = 20m,
                PlacedPrice = 18m,
                ExtendedPrice = 180m,
                ListTotal = 250m,
                ShowPlacedPrice = true,
                Currency = currency,
            });
        }

        [Fact]
        public async Task Handle_ProductsPricesSumWithoutItems_PricesNothing()
        {
            // Act
            var result = await new GetPricesSumQueryHandler(_cartAggregateRepositoryMock.Object).Handle(new GetProductsPricesSumQuery { StoreId = "store-1" }, CancellationToken.None);

            // Assert
            result.Total.Should().Be(0m);
            result.Items.Should().BeEmpty();
            _cartAggregateRepositoryMock.Verify(x => x.GetCartForShoppingCartAsync(It.IsAny<ShoppingCart>(), It.IsAny<string>()), Times.Never());
        }

        private static Mock<CartAggregate> CreateCartAggregate(Currency currency, ShoppingCart cart)
        {
            var mock = new Mock<CartAggregate>(
                MockBehavior.Loose, null, null, null, null, null, null, null, null, null, null, null, null);

            // Cart and Currency have protected setters and are non-virtual, so they are set via reflection
            typeof(CartAggregate).GetProperty(nameof(CartAggregate.Cart)).SetValue(mock.Object, cart);
            typeof(CartAggregate).GetProperty(nameof(CartAggregate.Currency)).SetValue(mock.Object, currency);

            mock.Setup(x => x.RecalculateAsync()).ReturnsAsync(mock.Object);

            return mock;
        }
    }
}
