using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Execution;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCatalog.Core.Authorization;
using VirtoCommerce.XCatalog.Core.Models;
using VirtoCommerce.XCatalog.Core.Queries;
using VirtoCommerce.XCatalog.Data.Queries;
using Xunit;
using StoreSetting = VirtoCommerce.StoreModule.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Tests.Queries
{
    public class GetProductConfigurationQueryBuilderTests
    {
        private const string StoreId = "store";

        [Fact]
        public async Task Resolve_AnonymousUserAndStoreDisallowingAnonymousUsers_ThrowsUnauthorizedWithoutSendingAnyQuery()
        {
            var mediator = CreateMediator(productVisible: true);
            var sut = CreateBuilder(CreateStore(allowAnonymousUsers: false));
            var context = CreateContext(mediator.Object, authenticated: false, StoreId);

            var exception = await Assert.ThrowsAnyAsync<ExecutionError>(() => sut.InvokeResolve(context));

            exception.Code.Should().Be("Unauthorized");
            VerifyProductsLoaded(mediator, Times.Never());
            VerifyConfigurationQuerySent(mediator, Times.Never());
        }

        [Fact]
        public async Task Resolve_AnonymousUserAndUnknownStore_ThrowsUnauthorizedWithoutSendingAnyQuery()
        {
            var mediator = CreateMediator(productVisible: true);
            var sut = CreateBuilder(store: null);
            var context = CreateContext(mediator.Object, authenticated: false, "unknown-store");

            var exception = await Assert.ThrowsAnyAsync<ExecutionError>(() => sut.InvokeResolve(context));

            exception.Code.Should().Be("Unauthorized");
            VerifyProductsLoaded(mediator, Times.Never());
            VerifyConfigurationQuerySent(mediator, Times.Never());
        }

        [Fact]
        public async Task Resolve_SignedInUserAndUnknownStore_ReturnsEmptyResponseWithoutSendingAnyQuery()
        {
            var mediator = CreateMediator(productVisible: true);
            var sut = CreateBuilder(store: null);
            var context = CreateContext(mediator.Object, authenticated: true, "unknown-store");

            var (_, response) = await sut.InvokeResolve(context);

            response.ConfigurationSections.Should().BeEmpty();
            VerifyProductsLoaded(mediator, Times.Never());
            VerifyConfigurationQuerySent(mediator, Times.Never());
        }

        [Fact]
        public async Task Resolve_SignedInUserAndProductNotVisibleInStore_ReturnsEmptyResponseWithoutSendingTheConfigurationQuery()
        {
            var mediator = CreateMediator(productVisible: false);
            var sut = CreateBuilder(CreateStore(allowAnonymousUsers: false));
            var context = CreateContext(mediator.Object, authenticated: true, StoreId);

            var (_, response) = await sut.InvokeResolve(context);

            response.ConfigurationSections.Should().BeEmpty();
            VerifyProductsLoaded(mediator, Times.Once());
            VerifyConfigurationQuerySent(mediator, Times.Never());
        }

        [Fact]
        public async Task Resolve_SignedInUserAndProductVisibleInStore_SendsTheConfigurationQuery()
        {
            var mediator = CreateMediator(productVisible: true);
            var sut = CreateBuilder(CreateStore(allowAnonymousUsers: false));
            var context = CreateContext(mediator.Object, authenticated: true, StoreId);

            await sut.InvokeResolve(context);

            VerifyProductsLoaded(mediator, Times.Once());
            VerifyConfigurationQuerySent(mediator, Times.Once());
        }

        [Fact]
        public async Task Resolve_AnonymousUserAndStoreAllowingAnonymousUsersAndProductVisible_SendsTheConfigurationQuery()
        {
            var mediator = CreateMediator(productVisible: true);
            var sut = CreateBuilder(CreateStore(allowAnonymousUsers: true));
            var context = CreateContext(mediator.Object, authenticated: false, StoreId);

            await sut.InvokeResolve(context);

            VerifyProductsLoaded(mediator, Times.Once());
            VerifyConfigurationQuerySent(mediator, Times.Once());
        }

        private static Store CreateStore(bool allowAnonymousUsers)
        {
            return new Store
            {
                Id = StoreId,
                Settings =
                [
                    new ObjectSettingEntry(StoreSetting.AllowAnonymousUsers)
                    {
                        Value = allowAnonymousUsers,
                    },
                ],
            };
        }

        private static Mock<IMediator> CreateMediator(bool productVisible)
        {
            var products = productVisible ? new List<ExpProduct> { new ExpProduct() } : [];

            var mediator = new Mock<IMediator>(MockBehavior.Strict);
            mediator
                .Setup(x => x.Send(It.IsAny<IRequest<LoadProductResponse>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new LoadProductResponse(products));
            mediator
                .Setup(x => x.Send(It.IsAny<IRequest<ProductConfigurationQueryResponse>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ProductConfigurationQueryResponse());

            return mediator;
        }

        private static void VerifyProductsLoaded(Mock<IMediator> mediator, Times times)
        {
            mediator.Verify(x => x.Send(It.IsAny<IRequest<LoadProductResponse>>(), It.IsAny<CancellationToken>()), times);
        }

        private static void VerifyConfigurationQuerySent(Mock<IMediator> mediator, Times times)
        {
            mediator.Verify(x => x.Send(It.IsAny<IRequest<ProductConfigurationQueryResponse>>(), It.IsAny<CancellationToken>()), times);
        }

        private static TestBuilder CreateBuilder(Store store)
        {
            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync(store is null ? [] : [store]);

            var currencyService = new Mock<ICurrencyService>();
            currencyService
                .Setup(x => x.GetAllCurrenciesAsync())
                .ReturnsAsync([]);

            var authorizationServices = new ServiceCollection();
            authorizationServices.AddLogging();
            authorizationServices.AddAuthorization();
            authorizationServices.AddSingleton<IAuthorizationHandler, CanAccessStoreAuthorizationHandler>();
            var authorizationService = authorizationServices.BuildServiceProvider().GetRequiredService<IAuthorizationService>();

            return new TestBuilder(authorizationService, storeService.Object, currencyService.Object);
        }

        private static ResolveFieldContext<object> CreateContext(IMediator mediator, bool authenticated, string storeId)
        {
            var services = new ServiceCollection();
            services.AddSingleton(mediator);

            var identity = authenticated ? new ClaimsIdentity("test") : new ClaimsIdentity();

            return new ResolveFieldContext<object>
            {
                RequestServices = services.BuildServiceProvider(),
                Arguments = new Dictionary<string, ArgumentValue>
                {
                    ["StoreId"] = new ArgumentValue(storeId, ArgumentSource.Literal),
                    ["ConfigurableProductId"] = new ArgumentValue("product", ArgumentSource.Literal),
                },
                UserContext = new GraphQLUserContext(new ClaimsPrincipal(identity)),
            };
        }

        private sealed class TestBuilder : GetProductConfigurationQueryBuilder
        {
            public TestBuilder(IAuthorizationService authorizationService, IStoreService storeService, ICurrencyService currencyService)
                : base(authorizationService, storeService, currencyService)
            {
            }

            public Task<(GetProductConfigurationQuery, ProductConfigurationQueryResponse)> InvokeResolve(IResolveFieldContext<object> context)
            {
                return Resolve(context);
            }
        }
    }
}
