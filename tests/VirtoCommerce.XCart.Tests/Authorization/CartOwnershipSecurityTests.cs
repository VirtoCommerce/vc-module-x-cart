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
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CartModule.Core.Model.Search;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.FileExperienceApi.Core.Services;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.ShippingModule.Core.Services;
using VirtoCommerce.Xapi.Core.Models;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Security.Authorization;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Authorization;
using VirtoCommerce.XCart.Data.Commands;
using VirtoCommerce.XCart.Data.Queries;
using VirtoCommerce.XCart.Data.Services;
using VirtoCommerce.XCart.Tests.Helpers;
using Xunit;
using static VirtoCommerce.Xapi.Core.ModuleConstants;
using CartType = VirtoCommerce.CartModule.Core.ModuleConstants.CartType;

namespace VirtoCommerce.XCart.Tests.Authorization
{
    /// <summary>
    /// A cart is reachable only by its owner (or, for a guest cart, by any guest), whatever ids the request names (VCST-7207).
    /// </summary>
    public class CartOwnershipSecurityTests : XCartMoqHelper
    {
        private const string CallerId = "caller-user";
        private const string VictimId = "victim-user";
        private const string OrgId = "org-1";

        static CartOwnershipSecurityTests()
        {
            ClaimsPrincipalExtensions.UserIdClaimTypes = [ClaimTypes.NameIdentifier];
        }

        // XCART-02
        [Fact]
        public async Task Anonymous_CartOfRegisteredUserWithoutContact_IsRefused()
        {
            var cart = new ShoppingCart { CustomerId = VictimId, IsAnonymous = true };

            var authorized = await AuthorizeAsync(cart, authenticated: false, registeredUserIds: [VictimId]);

            authorized.Should().BeFalse();
        }

        [Fact]
        public async Task Anonymous_GuestCart_IsAllowed()
        {
            var cart = new ShoppingCart { CustomerId = "guest-id", IsAnonymous = true };

            var authorized = await AuthorizeAsync(cart, authenticated: false);

            authorized.Should().BeTrue();
        }

        [Fact]
        public async Task GuestCartMerge_CartOfRegisteredUserWithoutContact_IsRefused()
        {
            var cart = new ShoppingCart { CustomerId = VictimId, IsAnonymous = true };

            var authorized = await AuthorizeAsync(new GuestCartResource(cart), authenticated: true, registeredUserIds: [VictimId]);

            authorized.Should().BeFalse();
        }

        [Fact]
        public async Task GuestCartMerge_GuestCart_IsAllowed()
        {
            var cart = new ShoppingCart { CustomerId = "guest-id", IsAnonymous = true };

            var authorized = await AuthorizeAsync(new GuestCartResource(cart), authenticated: true);

            authorized.Should().BeTrue();
        }

        // XCART-10
        [Fact]
        public async Task WishlistOperation_ColleagueRegularCart_IsRefused()
        {
            var cart = new ShoppingCart { CustomerId = VictimId, OrganizationId = OrgId, SharingSettings = [] };

            var authorized = await AuthorizeAsync(WishlistContext(cart), authenticated: true);

            authorized.Should().BeFalse();
        }

        // XCART-14
        [Fact]
        public async Task WishlistOperation_OwnRegularCart_IsRefused()
        {
            var cart = new ShoppingCart { CustomerId = CallerId, SharingSettings = [] };

            var authorized = await AuthorizeAsync(WishlistContext(cart), authenticated: true);

            authorized.Should().BeFalse();
        }

        [Theory]
        [InlineData(CartType.Wishlist)]
        [InlineData(CartType.SavedForLater)]
        public async Task WishlistOperation_OwnList_IsAllowed(string type)
        {
            var cart = new ShoppingCart { CustomerId = CallerId, Type = type, SharingSettings = [] };

            var authorized = await AuthorizeAsync(WishlistContext(cart), authenticated: true);

            authorized.Should().BeTrue();
        }

        // XCART-16
        [Fact]
        public async Task ChangeCartCurrency_UserIdOfAnotherUser_UsesTheOwnerOfTheAuthorizedCart()
        {
            var ownCart = GetValidCartAggregate();
            ownCart.Cart.CustomerId = CallerId;
            ownCart.Cart.OrganizationId = null;

            ShoppingCartSearchCriteria searched = null;
            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync(ownCart.Cart.Id, It.IsAny<string>())).ReturnsAsync(ownCart);
            repository
                .Setup(x => x.GetCartAsync(It.IsAny<ShoppingCartSearchCriteria>(), It.IsAny<string>()))
                .Callback((ShoppingCartSearchCriteria criteria, string _) => searched = criteria)
                .ReturnsAsync(GetValidCartAggregate());

            var handler = new ChangeCartCurrencyCommandHandler(repository.Object, _cartProductServiceMock.Object, Mock.Of<IFileUploadService>(), _cartItemBuilder);

            await handler.Handle(new ChangeCartCurrencyCommand { CartId = ownCart.Cart.Id, UserId = VictimId, StoreId = "other-store", NewCurrencyCode = "EUR" }, CancellationToken.None);

            searched.Should().NotBeNull();
            searched.CustomerId.Should().Be(CallerId);
            searched.StoreId.Should().Be(ownCart.Cart.StoreId);
        }

        // XCART-19
        [Fact]
        public async Task PricesSum_CartOfAnotherUser_IsRefused()
        {
            var victimCart = GetValidCartAggregate();
            victimCart.Cart.CustomerId = VictimId;

            var act = () => PricesSumAsync(victimCart);

            await act.Should().ThrowAsync<AuthorizationError>();
        }

        [Fact]
        public async Task PricesSum_OwnCart_IsAllowed()
        {
            var ownCart = GetValidCartAggregate();
            ownCart.Cart.CustomerId = CallerId;

            var act = () => PricesSumAsync(ownCart);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task PricesSum_PricesForTheCartOwner_NotForTheRequestedUser()
        {
            var ownCart = GetValidCartAggregate();
            ownCart.Cart.CustomerId = CallerId;

            ShoppingCart priced = null;
            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync(ownCart.Cart.Id, It.IsAny<string>())).ReturnsAsync(ownCart);
            repository
                .Setup(x => x.GetCartForShoppingCartAsync(It.IsAny<ShoppingCart>(), It.IsAny<string>()))
                .Callback((ShoppingCart cart, string _) => priced = cart)
                .ReturnsAsync(GetValidCartAggregate());

            var handler = new GetPricesSumQueryHandler(repository.Object);
            await handler.Handle(new GetPricesSumQuery { CartId = ownCart.Cart.Id, UserId = VictimId, LineItemIds = ["x"] }, CancellationToken.None);

            priced.CustomerId.Should().Be(CallerId);
        }

        [Fact]
        public async Task PricesSum_ItemsForAnotherUser_ArePricedForTheCaller()
        {
            var request = new GetPricesSumQuery { UserId = VictimId, Items = [new NewCartItem("prod-1", 1)] };

            await PricesSumAsync(request);

            request.UserId.Should().Be(CallerId);
        }

        // XCART-20
        [Fact]
        public async Task RemoveCart_IdThatResolvesToNoCart_DeletesNothing()
        {
            var repository = new Mock<ICartAggregateRepository>();

            var result = await new RemoveCartCommandHandler(repository.Object).Handle(new RemoveCartCommand { CartId = "victim-cart " }, CancellationToken.None);

            result.Should().BeFalse();
            repository.Verify(x => x.RemoveCartAsync(It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task RemoveCart_DeletesTheLoadedCartById()
        {
            var cart = GetValidCartAggregate();
            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync("CART-ID", It.IsAny<IList<string>>(), It.IsAny<string>())).ReturnsAsync(cart);

            await new RemoveCartCommandHandler(repository.Object).Handle(new RemoveCartCommand { CartId = "CART-ID" }, CancellationToken.None);

            repository.Verify(x => x.RemoveCartAsync(cart.Cart.Id), Times.Once());
        }

        // XCART-07
        [Fact]
        public void ProductConfiguration_UserIdOfAnotherUser_IsReplacedByTheCaller()
        {
            var principal = Principal(authenticated: true);
            var context = new Mock<IResolveFieldContext>();
            context.SetupGet(x => x.Arguments).Returns(new Dictionary<string, ArgumentValue>
            {
                ["userId"] = new ArgumentValue(VictimId, ArgumentSource.Literal),
                ["configurableProductId"] = new ArgumentValue("product", ArgumentSource.Literal),
            });
            context.SetupGet(x => x.User).Returns(principal);
            context.SetupGet(x => x.UserContext).Returns(new GraphQLUserContext(principal));

            var query = new GetProductConfigurationQuery();
            query.Map(context.Object);

            query.UserId.Should().Be(CallerId);
        }

        // XCART-12
        [Fact]
        public async Task AddOrUpdateCartShipment_UserIdOfAnotherUser_SavesTheAddressForTheCartOwner()
        {
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.Cart.CustomerId = CallerId;
            cartAggregate.Cart.IsAnonymous = false;
            cartAggregate.Cart.Shipments.Clear();

            var repository = new Mock<ICartAggregateRepository>();
            repository.Setup(x => x.GetCartByIdAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(cartAggregate);
            var preferences = new Mock<ICustomerPreferenceService>();

            var handler = new AddOrUpdateCartShipmentCommandHandler(repository.Object, Mock.Of<ICartAvailMethodsService>(), Mock.Of<IPickupLocationService>(), preferences.Object);
            await handler.Handle(new AddOrUpdateCartShipmentCommand
            {
                CartId = cartAggregate.Cart.Id,
                UserId = VictimId,
                Shipment = new ExpCartShipment { DeliveryAddress = new Optional<ExpCartAddress>(new ExpCartAddress { City = new Optional<string>("City") }) },
            }, CancellationToken.None);

            preferences.Verify(x => x.SaveValue(VictimId, It.IsAny<IList<string>>(), It.IsAny<string>()), Times.Never());
            preferences.Verify(x => x.SaveValue(CallerId, It.IsAny<IList<string>>(), It.IsAny<string>()), Times.Once());
        }

        // XCART-21
        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public async Task CartSearch_EmptyUserId_SearchesTheAnonymousUserOnly(string userId)
        {
            ShoppingCartSearchCriteria searched = null;
            var searchService = new Mock<IShoppingCartSearchService>();
            searchService
                .Setup(x => x.SearchAsync(It.IsAny<ShoppingCartSearchCriteria>(), It.IsAny<bool>()))
                .Callback((ShoppingCartSearchCriteria criteria, bool _) => searched = criteria)
                .ReturnsAsync(new ShoppingCartSearchResult { Results = [] });

            var repository = new CartAggregateRepository(
                () => GetValidCartAggregate(), searchService.Object, Mock.Of<IShoppingCartService>(), _currencyServiceMock.Object,
                Mock.Of<IMemberResolver>(), _crudStoreServiceMock.Object, _cartProductServiceMock.Object, Mock.Of<IPlatformMemoryCache>(),
                Mock.Of<IFileUploadService>(), Microsoft.Extensions.Options.Options.Create(new XCartOptions()));

            await repository.GetCartAsync(new ShoppingCartSearchCriteria { StoreId = "store", CustomerId = userId }, "en-US");

            searched.CustomerId.Should().Be(AnonymousUser.UserName);
        }

        private static WishlistUserContext WishlistContext(ShoppingCart cart)
        {
            return new WishlistUserContext
            {
                CurrentUserId = CallerId,
                CurrentOrganizationId = OrgId,
                RequestedAccess = CartSharingAccess.Write,
                Cart = cart,
            };
        }

        private static async Task<bool> AuthorizeAsync(object resource, bool authenticated, string[] registeredUserIds = null)
        {
            var handler = new CanAccessCartAuthorizationHandler(
                () => UserManager(registeredUserIds ?? []),
                Mock.Of<IShoppingCartService>(),
                CartSharingScopeFixtures.SharingService());

            var requirement = new CanAccessCartAuthorizationRequirement();
            var context = new AuthorizationHandlerContext([requirement], Principal(authenticated), resource);

            await handler.HandleAsync(context);

            return context.HasSucceeded;
        }

        private static ClaimsPrincipal Principal(bool authenticated)
        {
            return authenticated
                ? new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, CallerId)], "Test"))
                : new ClaimsPrincipal(new ClaimsIdentity());
        }

        private static UserManager<ApplicationUser> UserManager(string[] registeredUserIds)
        {
            var userManager = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
            userManager
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .ReturnsAsync((string id) => Array.IndexOf(registeredUserIds, id) >= 0 ? new ApplicationUser { Id = id } : null);

            return userManager.Object;
        }

        private static async Task PricesSumAsync(CartAggregate cart)
        {
            await PricesSumAsync(new GetPricesSumQuery { CartId = cart.Cart.Id }, cart.Cart);
        }

        private static async Task PricesSumAsync(GetPricesSumQuery request, ShoppingCart cart = null)
        {
            var cartService = new Mock<IShoppingCartService>();
            cartService
                .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync(cart == null ? [] : [cart]);

            var handler = new CanAccessCartAuthorizationHandler(() => UserManager([]), Mock.Of<IShoppingCartService>(), CartSharingScopeFixtures.SharingService());
            var authorizationService = new Mock<IAuthorizationService>();
            authorizationService
                .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
                .Returns(async (ClaimsPrincipal user, object resource, IEnumerable<IAuthorizationRequirement> requirements) =>
                {
                    var authorizationContext = new AuthorizationHandlerContext(requirements, user, resource);
                    await handler.HandleAsync(authorizationContext);

                    return authorizationContext.HasSucceeded ? AuthorizationResult.Success() : AuthorizationResult.Failed();
                });

            var principal = Principal(authenticated: true);
            var context = new Mock<IResolveFieldContext<object>>();
            context.SetupGet(x => x.User).Returns(principal);
            context.SetupGet(x => x.UserContext).Returns(new GraphQLUserContext(principal));
            context.SetupGet(x => x.RequestServices).Returns(new ServiceCollection().AddSingleton(cartService.Object).BuildServiceProvider());

            var builder = new TestablePricesSumQueryBuilder(authorizationService.Object);

            await builder.BeforeSend(context.Object, request);
        }

        private sealed class TestablePricesSumQueryBuilder(IAuthorizationService authorizationService) : GetPricesSumQueryBuilder(authorizationService)
        {
            public Task BeforeSend(IResolveFieldContext<object> context, GetPricesSumQuery request) => BeforeMediatorSend(context, request);
        }
    }
}
