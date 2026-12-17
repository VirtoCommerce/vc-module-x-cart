using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using Microsoft.AspNetCore.Authorization;
using Moq;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Commands;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Builders;

/// <summary>
/// VCST-7351: a null command reaches the builders, because a nullable variable with a default value is accepted in a non-null position.
/// </summary>
public class NullCommandBuilderTests
{
    public static IEnumerable<object[]> Builders()
    {
        yield return [nameof(CreateConfiguredLineItemBuilder), new Func<IResolveFieldContext<object>, Task>(x => new TestCreateConfiguredLineItemBuilder(Strict<IAuthorizationService>()).InvokeResolve(x))];
        yield return [nameof(CreateCartFromWishlistCommandBuilder), new Func<IResolveFieldContext<object>, Task>(x => new TestCreateCartFromWishlistCommandBuilder(Strict<IShoppingCartService>(), Strict<IMemberResolver>(), Strict<IAuthorizationService>(), Strict<ICartSharingService>()).InvokeResolve(x))];
        yield return [nameof(MoveFromSavedForLaterItemsCommandBuilder), new Func<IResolveFieldContext<object>, Task>(x => new TestMoveFromSavedForLaterItemsCommandBuilder(Strict<IAuthorizationService>(), Strict<ICartAggregateRepository>(), Strict<IDistributedLock>()).InvokeResolve(x))];
        yield return [nameof(MoveToSavedForLaterItemsCommandBuilder), new Func<IResolveFieldContext<object>, Task>(x => new TestMoveToSavedForLaterItemsCommandBuilder(Strict<IAuthorizationService>(), Strict<ICartAggregateRepository>(), Strict<IDistributedLock>()).InvokeResolve(x))];
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public async Task Resolve_NullCommand_ThrowsValidationError(string builderName, Func<IResolveFieldContext<object>, Task> resolve)
    {
        var context = new ResolveFieldContext<object>
        {
            UserContext = new GraphQLUserContext(new ClaimsPrincipal(new ClaimsIdentity())),
        };

        var act = () => resolve(context);

        var error = await act.Should().ThrowAsync<ExecutionError>($"{builderName} must reject a null command");
        error.Which.Code.Should().Be(Constants.ValidationErrorCode);
    }

    private static T Strict<T>() where T : class
    {
        return new Mock<T>(MockBehavior.Strict).Object;
    }

    private sealed class TestCreateConfiguredLineItemBuilder(IAuthorizationService authorizationService)
        : CreateConfiguredLineItemBuilder(authorizationService)
    {
        public Task InvokeResolve(IResolveFieldContext<object> context)
        {
            return Resolve(context);
        }
    }

    private sealed class TestCreateCartFromWishlistCommandBuilder(
        IShoppingCartService cartService,
        IMemberResolver memberResolver,
        IAuthorizationService authorizationService,
        ICartSharingService cartSharingService)
        : CreateCartFromWishlistCommandBuilder(cartService, memberResolver, authorizationService, cartSharingService)
    {
        public Task InvokeResolve(IResolveFieldContext<object> context)
        {
            return Resolve(context);
        }
    }

    private sealed class TestMoveFromSavedForLaterItemsCommandBuilder(
        IAuthorizationService authorizationService,
        ICartAggregateRepository cartRepository,
        IDistributedLock distributedLock)
        : MoveFromSavedForLaterItemsCommandBuilder(authorizationService, cartRepository, distributedLock)
    {
        public Task InvokeResolve(IResolveFieldContext<object> context)
        {
            return Resolve(context);
        }
    }

    private sealed class TestMoveToSavedForLaterItemsCommandBuilder(
        IAuthorizationService authorizationService,
        ICartAggregateRepository cartRepository,
        IDistributedLock distributedLock)
        : MoveToSavedForLaterItemsCommandBuilder(authorizationService, cartRepository, distributedLock)
    {
        public Task InvokeResolve(IResolveFieldContext<object> context)
        {
            return Resolve(context);
        }
    }
}
