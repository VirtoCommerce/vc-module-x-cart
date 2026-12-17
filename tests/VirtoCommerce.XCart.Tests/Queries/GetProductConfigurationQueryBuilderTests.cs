using System;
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
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCatalog.Data.Queries;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Queries
{
    public class GetProductConfigurationQueryBuilderTests
    {
        [Fact]
        public async Task Resolve_UnknownStore_DoesNotThrowNullReferenceException()
        {
            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync([]);

            var currencyService = new Mock<ICurrencyService>();
            currencyService
                .Setup(x => x.GetAllCurrenciesAsync())
                .ReturnsAsync([]);

            var mediator = new Mock<IMediator>();
            mediator
                .Setup(x => x.Send(It.IsAny<GetProductConfigurationQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ProductConfigurationQueryResponse)null);

            var services = new ServiceCollection();
            services.AddSingleton(mediator.Object);

            var context = new ResolveFieldContext<object>
            {
                RequestServices = services.BuildServiceProvider(),
                Arguments = new Dictionary<string, ArgumentValue>
                {
                    ["StoreId"] = new ArgumentValue("unknown-store", ArgumentSource.Literal),
                },
                UserContext = new GraphQLUserContext(new ClaimsPrincipal(new ClaimsIdentity())),
            };

            var sut = new TestBuilder(Mock.Of<IAuthorizationService>(), storeService.Object, currencyService.Object);

            var act = () => sut.InvokeResolve(context);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task Resolve_UnknownStore_ReturnsEmptyResponseWithoutSendingTheQuery()
        {
            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync([]);

            var currencyService = new Mock<ICurrencyService>();
            currencyService
                .Setup(x => x.GetAllCurrenciesAsync())
                .ReturnsAsync([]);

            var mediator = new Mock<IMediator>();

            var services = new ServiceCollection();
            services.AddSingleton(mediator.Object);

            var context = new ResolveFieldContext<object>
            {
                RequestServices = services.BuildServiceProvider(),
                Arguments = new Dictionary<string, ArgumentValue>
                {
                    ["StoreId"] = new ArgumentValue("unknown-store", ArgumentSource.Literal),
                },
                UserContext = new GraphQLUserContext(new ClaimsPrincipal(new ClaimsIdentity())),
            };

            var sut = new TestBuilder(Mock.Of<IAuthorizationService>(), storeService.Object, currencyService.Object);

            var (_, response) = await sut.InvokeResolve(context);

            mediator.Verify(x => x.Send(It.IsAny<GetProductConfigurationQuery>(), It.IsAny<CancellationToken>()), Times.Never);
            response.ConfigurationSections.Should().BeEmpty();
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
