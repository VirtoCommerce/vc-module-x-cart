using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Execution;
using GraphQL.Types;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Security.Authorization;
using VirtoCommerce.Xapi.Core.Services;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Schemas;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Schemas;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Schemas
{
    /// <summary>
    /// removeCart used to skip authorization when the id resolved to no cart, while the delete could still match a row (VCST-7207).
    /// </summary>
    public class PurchaseSchemaRemoveCartTests
    {
        private const string CallerId = "caller-user";

        static PurchaseSchemaRemoveCartTests()
        {
            ClaimsPrincipalExtensions.UserIdClaimTypes = [ClaimTypes.NameIdentifier];
        }

        [Fact]
        public async Task IdThatResolvesToNoCart_IsRefused()
        {
            var mediator = new Mock<IMediator>();

            var act = () => RemoveAsync("victim-cart ", [], mediator);

            await act.Should().ThrowAsync<AuthorizationError>();
            mediator.Verify(x => x.Send(It.IsAny<RemoveCartCommand>(), It.IsAny<CancellationToken>()), Times.Never());
        }

        [Fact]
        public async Task OwnCart_IsRemoved()
        {
            var mediator = new Mock<IMediator>();

            await RemoveAsync("own-cart", [new ShoppingCart { Id = "own-cart", CustomerId = CallerId }], mediator);

            mediator.Verify(x => x.Send(It.IsAny<RemoveCartCommand>(), It.IsAny<CancellationToken>()), Times.Once());
        }

        private static async Task RemoveAsync(string cartId, List<ShoppingCart> carts, Mock<IMediator> mediator)
        {
            var cartService = new Mock<IShoppingCartService>();
            cartService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync((IList<string> ids, string _, bool _) => carts.Where(x => ids.Contains(x.Id)).ToList());

            var distributedLock = new Mock<IDistributedLock>();
            distributedLock
                .Setup(x => x.AcquireAsync(It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Mock.Of<IDistributedLockHandle>());

            mediator.Setup(x => x.Send(It.IsAny<RemoveCartCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var authorizationService = new Mock<IAuthorizationService>();
            authorizationService
                .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
                .ReturnsAsync((ClaimsPrincipal _, object resource, IEnumerable<IAuthorizationRequirement> _) =>
                    resource is ShoppingCart { CustomerId: CallerId } ? AuthorizationResult.Success() : AuthorizationResult.Failed());

            var purchaseSchema = new PurchaseSchema(
                authorizationService.Object,
                cartService.Object,
                Mock.Of<IShoppingCartSearchService>(),
                distributedLock.Object,
                Mock.Of<IUserManagerCore>(),
                Mock.Of<IMemberResolver>(),
                Mock.Of<ICartSharingService>());

            var schema = new Schema { Query = new ObjectGraphType(), Mutation = new ObjectGraphType() };
            purchaseSchema.Build(schema);
            var field = schema.Mutation.Fields.Find("removeCart");
            field.Arguments.Find("command").ResolvedType = InitializedCommandType();

            var services = new Mock<IServiceProvider>();
            services.Setup(x => x.GetService(typeof(IMediator))).Returns(mediator.Object);

            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, CallerId)], "Test"));
            var command = new Dictionary<string, object> { ["cartId"] = cartId, ["userId"] = CallerId };

            var context = new Mock<IResolveFieldContext>();
            context.SetupGet(x => x.Arguments).Returns(new Dictionary<string, ArgumentValue>
            {
                ["command"] = new ArgumentValue(command, ArgumentSource.Literal),
            });
            context.SetupGet(x => x.User).Returns(principal);
            context.SetupGet(x => x.RequestServices).Returns(services.Object);
            context.SetupGet(x => x.UserContext).Returns(new GraphQLUserContext(principal));
            context.SetupGet(x => x.FieldDefinition).Returns(field);

            await field.Resolver.ResolveAsync(context.Object);
        }

        private static IGraphType InitializedCommandType()
        {
            var query = new ObjectGraphType { Name = "Query" };
            query.Field<StringGraphType>("probe").Argument<NonNullGraphType<InputRemoveCartType>>("command");
            new Schema { Query = query }.Initialize();

            return query.Fields.Find("probe").Arguments.Find("command").ResolvedType;
        }
    }
}
