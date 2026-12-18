using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Data.Commands;
using VirtoCommerce.XCatalog.Core.Authorization;
using Xunit;
using StoreSetting = VirtoCommerce.StoreModule.Core.ModuleConstants.Settings.General;

namespace VirtoCommerce.XCart.Tests.Commands
{
    public class CreateConfiguredLineItemBuilderTests
    {
        private const string StoreId = "store";

        [Fact]
        public async Task Resolve_AnonymousUserAndStoreDisallowingAnonymousUsers_ThrowsUnauthorizedBeforeTheHandlerRuns()
        {
            var mediator = new Mock<IMediator>(MockBehavior.Strict);
            var sut = new TestBuilder(CreateAuthorizationService(), CreateStoreService(CreateStore(allowAnonymousUsers: false)));
            var context = CreateContext(mediator.Object);

            var exception = await Assert.ThrowsAnyAsync<ExecutionError>(() => sut.InvokeResolve(context));

            exception.Code.Should().Be("Unauthorized");
            mediator.VerifyNoOtherCalls();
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

        private static IAuthorizationService CreateAuthorizationService()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization();
            services.AddSingleton<IAuthorizationHandler, CanAccessStoreAuthorizationHandler>();

            return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
        }

        private static IStoreService CreateStoreService(Store store)
        {
            var storeService = new Mock<IStoreService>();
            storeService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync([store]);

            return storeService.Object;
        }

        private static ResolveFieldContext<object> CreateContext(IMediator mediator)
        {
            var services = new ServiceCollection();
            services.AddSingleton(mediator);

            return new ResolveFieldContext<object>
            {
                RequestServices = services.BuildServiceProvider(),
                UserContext = new GraphQLUserContext(new ClaimsPrincipal(new ClaimsIdentity())),
            };
        }

        private sealed class TestBuilder : CreateConfiguredLineItemBuilder
        {
            public TestBuilder(IAuthorizationService authorizationService, IStoreService storeService)
                : base(authorizationService, storeService)
            {
            }

            protected override CreateConfiguredLineItemCommand GetRequest(IResolveFieldContext<object> context)
            {
                return new CreateConfiguredLineItemCommand { StoreId = StoreId, ConfigurableProductId = "product" };
            }

            public Task<(CreateConfiguredLineItemCommand, ExpConfigurationLineItem)> InvokeResolve(IResolveFieldContext<object> context)
            {
                return Resolve(context);
            }
        }
    }
}
