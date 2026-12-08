using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using MediatR;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model.Search;
using VirtoCommerce.CatalogModule.Core.Search;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Commands;
using VirtoCommerce.XCart.Data.Extensions;
using Xunit;
using XCartSettings = VirtoCommerce.XCart.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Tests.Handlers
{
    /// <summary>
    /// One request causes bounded work: list sizes and page sizes are capped and repeated entries are not repeated work (VCST-7207).
    /// </summary>
    public class RequestLimitTests
    {
        // XCART-11, XCART-17, XCART-18: the cap the cart mutations check before any work.
        [Fact]
        public async Task EnsureRequestSize_AboveTheSetting_IsRefused()
        {
            var context = ContextWithSetting(XCartSettings.MaxItemsPerRequest, 2);

            var act = () => context.EnsureRequestSizeAsync(3, XCartSettings.MaxItemsPerRequest);

            (await act.Should().ThrowAsync<ExecutionError>()).Which.Code.Should().Be(RequestLimitExtensions.RequestTooLargeErrorCode);
        }

        [Fact]
        public async Task EnsureRequestSize_WithinTheSetting_IsAllowed()
        {
            var context = ContextWithSetting(XCartSettings.MaxItemsPerRequest, 2);

            var act = () => context.EnsureRequestSizeAsync(2, XCartSettings.MaxItemsPerRequest);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task EnsureRequestSize_NoSettingsManager_UsesTheDefault()
        {
            var context = new Mock<IResolveFieldContext>();

            var act = () => context.Object.EnsureRequestSizeAsync((int)XCartSettings.MaxItemsPerRequest.DefaultValue + 1, XCartSettings.MaxItemsPerRequest);

            await act.Should().ThrowAsync<ExecutionError>();
        }

        // XCART-23
        [Theory]
        [InlineData(9999, 100)]
        [InlineData(20, 20)]
        [InlineData(-5, 0)]
        public async Task ClampPageSize_IsBoundedBySetting(int requested, int expected)
        {
            var context = ContextWithSetting(XCartSettings.MaxSearchPageSize, 100);

            var take = await context.ClampPageSizeAsync(requested);

            take.Should().Be(expected);
        }

        // XCART-13
        [Fact]
        public async Task AddWishlistBulkItem_RepeatedListIds_EachListIsChangedOnce()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(x => x.Send(It.IsAny<AddWishlistItemCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync((CartAggregate)null);

            await new AddWishlistBulkItemCommandHandler(mediator.Object).Handle(
                new AddWishlistBulkItemCommand { ListIds = ["list-1", "list-1", "LIST-1", "list-2"], ProductId = "product" },
                CancellationToken.None);

            mediator.Verify(x => x.Send(It.IsAny<AddWishlistItemCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        // XCART-17
        [Fact]
        public async Task UpdateCartQuantity_ManyItems_AreCombinedInLinearTime()
        {
            var items = Enumerable.Range(0, 50_000)
                .Select(i => new UpdateCartQuantityItem { ProductId = $"product-{i}", Quantity = 1 })
                .Concat([new UpdateCartQuantityItem { ProductId = "product-0", Quantity = 2 }])
                .ToList();

            var started = DateTime.UtcNow;
            var combined = TestableUpdateCartQuantityCommandHandler.Combine(new UpdateCartQuantityCommand { Items = items, CurrencyCode = "USD" });
            var elapsed = DateTime.UtcNow - started;

            combined.Should().HaveCount(50_000);
            combined[0].Quantity.Should().Be(3);
            elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
            await Task.CompletedTask;
        }

        // XCART-11
        [Fact]
        public async Task AddBulkItems_RepeatedSkus_AreSearchedOnceInOneQuery()
        {
            var criteriaSeen = new List<ProductIndexedSearchCriteria>();
            var searchService = new Mock<IProductIndexedSearchService>();
            searchService
                .Setup(x => x.SearchAsync(It.IsAny<ProductIndexedSearchCriteria>()))
                .Callback((ProductIndexedSearchCriteria criteria) => criteriaSeen.Add(new ProductIndexedSearchCriteria { Skip = criteria.Skip, Take = criteria.Take }))
                .ReturnsAsync((ProductIndexedSearchCriteria criteria) => new ProductIndexedSearchResult
                {
                    Items = criteria.Skip == 0 ? Enumerable.Range(0, 60).Select(i => new CatalogProduct { Id = $"id-{i}", Code = $"sku-{i}" }).ToArray() : [],
                    TotalCount = 60,
                });

            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync([new Store { Id = "store", Catalog = "catalog" }]);

            var mediator = new Mock<IMediator>();
            mediator
                .Setup(x => x.Send(It.IsAny<AddCartItemsCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Mock<CartAggregate>(MockBehavior.Loose, null, null, null, null, null, null, null, null, null, null, null, null).Object);

            var cartItems = Enumerable.Range(0, 60).SelectMany(i => new[] { $"sku-{i}", $"sku-{i}" })
                .Select(sku => new NewBulkCartItem { ProductSku = sku, Quantity = 1 })
                .ToList();

            await new AddCartItemsBulkCommandHandler(searchService.Object, storeService.Object, mediator.Object)
                .Handle(new AddCartItemsBulkCommand { StoreId = "store", CartItems = cartItems }, CancellationToken.None);

            criteriaSeen.Should().ContainSingle();
            criteriaSeen[0].Take.Should().BeGreaterThanOrEqualTo(60);
        }

        // XCART-18
        [Fact]
        public async Task UpdateWishListItems_RepeatedLineItem_LoadsProductsOnceAndChangesOnce()
        {
            var aggregate = new Mock<CartAggregate>(MockBehavior.Loose, null, null, null, null, null, null, null, null, null, null, null, null);
            typeof(CartAggregate).GetProperty(nameof(CartAggregate.Cart))!
                .SetValue(aggregate.Object, new ShoppingCart { Id = "list-1", Items = [new LineItem { Id = "li-1", ProductId = "p-1", Currency = "USD", Quantity = 1 }] });

            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(aggregate.Object);
            var productService = new Mock<ICartProductService>();
            productService
                .Setup(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()))
                .ReturnsAsync(new Dictionary<string, CartProduct>());

            var items = Enumerable.Repeat(new WishListItem { LineItemId = "li-1", Quantity = 2 }, 500).ToList();
            await new UpdateWishlistItemsCommandHandler(repository.Object, productService.Object)
                .Handle(new UpdateWishlistItemsCommand { ListId = "list-1", Items = items }, CancellationToken.None);

            productService.Verify(x => x.GetCartProductsAsync(It.IsAny<CartAggregate>(), It.IsAny<IList<(string CurrencyCode, string ProductId)>>()), Times.Once());
            aggregate.Verify(x => x.ChangeItemQuantityAsync(It.IsAny<ItemQtyAdjustment>()), Times.Once());
        }

        private static IResolveFieldContext ContextWithSetting(SettingDescriptor descriptor, int value)
        {
            var settingsManager = new Mock<ISettingsManager>();
            settingsManager
                .Setup(x => x.GetObjectSettingAsync(descriptor.Name, It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(new ObjectSettingEntry(descriptor) { Value = value });

            var services = new Mock<IServiceProvider>();
            services.Setup(x => x.GetService(typeof(ISettingsManager))).Returns(settingsManager.Object);

            var context = new Mock<IResolveFieldContext>();
            context.SetupGet(x => x.RequestServices).Returns(services.Object);

            return context.Object;
        }

        private sealed class TestableUpdateCartQuantityCommandHandler : UpdateCartQuantityCommandHandler
        {
            private TestableUpdateCartQuantityCommandHandler() : base(null, null)
            {
            }

            public static List<UpdateCartQuantityItem> Combine(UpdateCartQuantityCommand request) => CombineRequestItems(request);
        }
    }
}
