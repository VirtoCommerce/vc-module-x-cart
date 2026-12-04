using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.FileExperienceApi.Core.Extensions;
using VirtoCommerce.FileExperienceApi.Core.Models;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.XCart.Core.Commands.BaseCommands;
using VirtoCommerce.XCart.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;
using CartType = VirtoCommerce.CartModule.Core.ModuleConstants.CartType;

namespace VirtoCommerce.XCart.Data.Authorization
{
    public class CanAccessCartAuthorizationRequirement : PermissionAuthorizationRequirement
    {
        public CanAccessCartAuthorizationRequirement() : base("CanAccessCart")
        {
        }
    }

    public class CanAccessCartAuthorizationHandler : PermissionAuthorizationHandlerBase<CanAccessCartAuthorizationRequirement>
    {
        private readonly Func<UserManager<ApplicationUser>> _userManagerFactory;
        private readonly IShoppingCartService _shoppingCartService;
        private readonly ICartSharingService _cartSharingService;

        public CanAccessCartAuthorizationHandler(Func<UserManager<ApplicationUser>> userManagerFactory, IShoppingCartService shoppingCartService, ICartSharingService cartSharingService)
        {
            _userManagerFactory = userManagerFactory;
            _shoppingCartService = shoppingCartService;
            _cartSharingService = cartSharingService;
        }

        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CanAccessCartAuthorizationRequirement requirement)
        {
            var authorized = context.User.IsInRole(PlatformConstants.Security.SystemRoles.Administrator);

            if (!authorized)
            {
                var resource = context.Resource;

                if (resource is File file)
                {
                    authorized = file.OwnerIsEmpty();

                    if (!authorized && file.OwnerTypeIs<ShoppingCart>())
                    {
                        resource = await _shoppingCartService.GetByIdAsync(file.OwnerEntityId);
                    }
                }

                switch (resource)
                {
                    case string userId when context.User.Identity.IsAuthenticated:
                        authorized = userId == GetUserId(context);
                        break;
                    case string userId when !context.User.Identity.IsAuthenticated:
                        using (var userManager = _userManagerFactory())
                        {
                            var userById = await userManager.FindByIdAsync(userId);
                            authorized = userById == null;
                        }
                        break;
                    case ShoppingCart cart when context.User.Identity.IsAuthenticated:
                        authorized = cart.CustomerId == GetUserId(context);
                        break;
                    case ShoppingCart cart when !context.User.Identity.IsAuthenticated:
                        authorized = await IsGuestCartAsync(cart);
                        break;
                    case GuestCartResource guestCart:
                        authorized = await IsGuestCartAsync(guestCart.Cart);
                        break;
                    case IEnumerable<ShoppingCart> carts:
                        var user = GetUserId(context);
                        authorized = carts.All(x => x.CustomerId == user);
                        break;
                    case SearchCartQuery searchQuery:
                        var currentUserId = GetUserId(context);
                        if (searchQuery.UserId != null)
                        {
                            authorized = searchQuery.UserId == currentUserId;
                        }
                        else
                        {
                            searchQuery.UserId = currentUserId;
                            authorized = searchQuery.UserId != null;
                        }
                        break;
                    case WishlistUserContext wishlistUserContext:
                        authorized = CheckWishlistUserContext(wishlistUserContext);
                        break;
                    case WishlistCommand { WishlistUserContext: not null } wishlistCommand:
                        authorized = CheckWishlistUserContext(wishlistCommand.WishlistUserContext);
                        break;
                }
            }

            if (authorized)
            {
                context.Succeed(requirement);
            }
            else
            {
                context.Fail();
            }
        }

        private static string GetUserId(AuthorizationHandlerContext context)
        {
            return context.User.GetUserId();
        }

        /// <summary>
        /// A guest cart belongs to no registered account. IsAnonymous alone is not enough: it is set when the
        /// customer resolves to no member, which also holds for registered accounts without a contact.
        /// </summary>
        protected virtual async Task<bool> IsGuestCartAsync(ShoppingCart cart)
        {
            if (cart is not { IsAnonymous: true })
            {
                return false;
            }

            if (string.IsNullOrEmpty(cart.CustomerId))
            {
                return true;
            }

            using var userManager = _userManagerFactory();
            return await userManager.FindByIdAsync(cart.CustomerId) == null;
        }

        /// <summary>
        /// Wishlist operations work on lists only: a regular cart is reachable only through the cart operations.
        /// </summary>
        protected virtual bool IsList(ShoppingCart cart)
        {
            return cart.Type.EqualsIgnoreCase(CartType.Wishlist) || cart.Type.EqualsIgnoreCase(CartType.SavedForLater);
        }

        private bool CheckWishlistUserContext(WishlistUserContext context)
        {
            if (context.Cart != null && !IsList(context.Cart))
            {
                return false;
            }

            // A command may only act as the caller: userId names the owner of the list being created or cloned, and
            // a clone's source list is shared - so this has to run before the shared-cart branch returns (VCST-6125).
            if (!string.IsNullOrEmpty(context.UserId) && !context.UserId.EqualsIgnoreCase(context.CurrentUserId))
            {
                return false;
            }

            // Only the owner may remove a list. Fails closed when the cart could not be loaded.
            if (context.RequireOwner && !context.Cart.IsOwnedBy(context.CurrentUserId))
            {
                return false;
            }

            var result = true;
            if (context.Cart != null)
            {
                if (!context.Cart.SharingSettings.IsNullOrEmpty())
                {
                    return CheckSharedWishlistUserContext(context);
                }
                else if (context.Cart.Type == CartType.SavedForLater)
                {
                    result = context.Cart.IsOwnedBy(context.CurrentUserId)
                        || (context.Cart.OrganizationId != null && context.Cart.OrganizationId.EqualsIgnoreCase(context.CurrentOrganizationId));
                }
                else
                {
                    // Ignoring case, like the guards above: ids are strings holding GUIDs, and the owner check
                    // that admits a casing must not be followed by one that rejects it - that locks the owner
                    // out of their own list.
                    if (context.Cart.OrganizationId != null)
                    {
                        result = context.Cart.OrganizationId.EqualsIgnoreCase(context.CurrentOrganizationId);
                    }
                    else
                    {
                        result = context.Cart.IsOwnedBy(context.CurrentUserId);
                    }
                }
            }

            return result;
        }

        protected virtual bool CheckSharedWishlistUserContext(WishlistUserContext context)
        {
            var isAuthorized = _cartSharingService.IsAuthorized(context.Cart, context.CurrentUserId, context.CurrentOrganizationId);
            if (!isAuthorized)
            {
                return false;
            }

            var sharingAccess = _cartSharingService.GetSharingAccess(context.Cart, context.CurrentUserId);
            if (context.RequestedAccess.IsNullOrEmpty() || context.RequestedAccess == CartSharingAccess.Write && sharingAccess != CartSharingAccess.Write)
            {
                return false;
            }

            return true;
        }
    }
}
