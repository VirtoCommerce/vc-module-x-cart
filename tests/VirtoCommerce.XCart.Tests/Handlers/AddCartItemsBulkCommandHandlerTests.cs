using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MediatR;
using Moq;
using VirtoCommerce.CatalogModule.Core.Model.Search;
using VirtoCommerce.CatalogModule.Core.Search;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Data.Commands;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Handlers
{
    public class AddCartItemsBulkCommandHandlerTests
    {
        [Fact]
        public async Task Handle_UnknownStore_ThrowsAndDoesNotSearch()
        {
            var searchService = new Mock<IProductIndexedSearchService>();
            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync([]);
            var mediator = new Mock<IMediator>();

            var handler = new AddCartItemsBulkCommandHandler(searchService.Object, storeService.Object, mediator.Object);
            var command = new AddCartItemsBulkCommand
            {
                StoreId = "unknown-store",
                CartItems = [new NewBulkCartItem { ProductSku = "sku-1", Quantity = 1 }],
            };

            var act = () => handler.Handle(command, CancellationToken.None);

            await act.Should().ThrowAsync<OperationCanceledException>();
            searchService.Verify(x => x.SearchAsync(It.IsAny<ProductIndexedSearchCriteria>()), Times.Never);
        }
    }
}
