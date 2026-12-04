using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CartModule.Core.Model.Search;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.FileExperienceApi.Core.Extensions;
using VirtoCommerce.FileExperienceApi.Core.Services;
using VirtoCommerce.MarketingModule.Core.Model.Promotions;
using VirtoCommerce.Platform.Caching;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Extensions;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Core.Validators;
using static VirtoCommerce.CatalogModule.Core.ModuleConstants;
using static VirtoCommerce.Xapi.Core.ModuleConstants;
using CartAggregateBuilder = VirtoCommerce.Xapi.Core.Infrastructure.AsyncObjectBuilder<VirtoCommerce.XCart.Core.CartAggregate>;

namespace VirtoCommerce.XCart.Data.Services
{
    public class CartAggregateRepository : ICartAggregateRepository
    {
        private readonly Func<CartAggregate> _cartAggregateFactory;
        private readonly ICartProductService _cartProductsService;
        private readonly IShoppingCartSearchService _shoppingCartSearchService;
        private readonly IShoppingCartService _shoppingCartService;
        private readonly ICurrencyService _currencyService;
        private readonly IMemberResolver _memberResolver;
        private readonly IStoreService _storeService;
        private readonly IFileUploadService _fileUploadService;

        private readonly IPlatformMemoryCache _platformMemoryCache;
        private readonly XCartOptions _options;

        [Obsolete("Use the constructor with IOptions<XCartOptions>.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
        public CartAggregateRepository(
            Func<CartAggregate> cartAggregateFactory,
            IShoppingCartSearchService shoppingCartSearchService,
            IShoppingCartService shoppingCartService,
            ICurrencyService currencyService,
            IMemberResolver memberResolver,
            IStoreService storeService,
            ICartProductService cartProductsService,
            IPlatformMemoryCache platformMemoryCache,
            IFileUploadService fileUploadService)
            : this(cartAggregateFactory, shoppingCartSearchService, shoppingCartService, currencyService, memberResolver, storeService, cartProductsService, platformMemoryCache, fileUploadService, Options.Create(new XCartOptions()))
        {
        }

        public CartAggregateRepository(
            Func<CartAggregate> cartAggregateFactory,
            IShoppingCartSearchService shoppingCartSearchService,
            IShoppingCartService shoppingCartService,
            ICurrencyService currencyService,
            IMemberResolver memberResolver,
            IStoreService storeService,
            ICartProductService cartProductsService,
            IPlatformMemoryCache platformMemoryCache,
            IFileUploadService fileUploadService,
            IOptions<XCartOptions> options)
        {
            _cartAggregateFactory = cartAggregateFactory;
            _shoppingCartSearchService = shoppingCartSearchService;
            _shoppingCartService = shoppingCartService;
            _currencyService = currencyService;
            _memberResolver = memberResolver;
            _storeService = storeService;
            _cartProductsService = cartProductsService;
            _platformMemoryCache = platformMemoryCache;
            _fileUploadService = fileUploadService;
            _options = options.Value;
        }

        public virtual async Task SaveAsync(CartAggregate cartAggregate)
        {
            await cartAggregate.RecalculateAsync();
            cartAggregate.Cart.ModifiedDate = DateTime.UtcNow;

            await _shoppingCartService.SaveChangesAsync([cartAggregate.Cart]);

            // SaveChangesAsync assigns ids to newly persisted line items in-memory but does not back-fill
            // each configuration item's LineItemId. Stamp it centrally now (ids are real here) so the mutation
            // response returned to the GraphQL resolvers carries a consistent back-reference for every path that
            // builds configuration items — add-to-cart, move-from-saved-for-later and edit (VCST-5391).
            cartAggregate.SetConfigurationItemsLineItemId();

            await UpdateConfigurationFiles(cartAggregate.Cart);

            // Clear validation cache — cart state changed, cached results are stale.
            // This ensures the mutation response re-validates against the updated cart.
            cartAggregate.ClearValidationCache();

            ClearCache(cartAggregate.Id);
        }

        public async Task<CartAggregate> GetCartByIdAsync(string cartId, string cultureName = null)
        {
            return await GetCartByIdAsync(cartId, null, cultureName);
        }

        public async Task<CartAggregate> GetCartByIdAsync(string cartId, IList<string> productsIncludeFields, string cultureName = null)
        {
            return await GetCartByIdAsync(cartId, null, productsIncludeFields, cultureName);
        }

        public async Task<CartAggregate> GetCartByIdAsync(string cartId, string responseGroup, IList<string> productsIncludeFields, string cultureName = null)
        {
            if (CartAggregateBuilder.IsBuilding(out var cartAggregate))
            {
                return cartAggregate;
            }

            var cart = await _shoppingCartService.GetByIdAsync(cartId, responseGroup);
            if (cart != null)
            {
                // The group it was actually loaded with: caching a narrowed cart under "Full" would serve it to
                // a caller that asked for everything.
                return await InnerGetCartAggregateFromCartAsync(cart, cultureName ?? Language.InvariantLanguage.CultureName, productsIncludeFields, responseGroup);
            }
            return null;
        }

        public Task<CartAggregate> GetCartForShoppingCartAsync(ShoppingCart cart, string cultureName = null)
        {
            if (CartAggregateBuilder.IsBuilding(out var cartAggregate))
            {
                return Task.FromResult(cartAggregate);
            }

            return InnerGetCartAggregateFromCartAsync(cart, cultureName ?? Language.InvariantLanguage.CultureName, CartResponseGroup.Full.ToString());
        }

        public async Task<CartAggregate> GetCartAsync(ICartRequest cartRequest, string responseGroup = null)
        {
            if (CartAggregateBuilder.IsBuilding(out var cartAggregate))
            {
                return cartAggregate;
            }

            var criteria = AbstractTypeFactory<ShoppingCartSearchCriteria>.TryCreateInstance();
            criteria.StoreId = cartRequest.StoreId; // IMPORTANT! Need to specify customerId, otherwise any user cart could be returned while we expect anonymous in this case.
            criteria.CustomerId = cartRequest.UserId.EmptyToNull() ?? AnonymousUser.UserName;
            criteria.OrganizationId = cartRequest.OrganizationId;
            criteria.OrganizationIdIsEmpty = string.IsNullOrEmpty(cartRequest.OrganizationId);
            criteria.Name = cartRequest.CartName;
            criteria.Currency = cartRequest.CurrencyCode;
            criteria.Type = cartRequest.CartType;
            criteria.ResponseGroup = EnumUtility.SafeParseFlags(responseGroup, CartResponseGroup.Full).ToString();

            var cartSearchResult = await _shoppingCartSearchService.SearchAllAsync(criteria);
            //The null value for the Type parameter should be interpreted as a valuable parameter, and we must return a cart object with Type property that has null exactly set.
            //otherwise, for the case where the system contains carts with different Types, the resulting cart may be a random result.
            var cart = cartSearchResult.FirstOrDefault(x => cartRequest.CartType != null || x.Type == null);
            if (cart != null)
            {
                return await InnerGetCartAggregateFromCartAsync(cart.Clone() as ShoppingCart, cartRequest.CultureName, criteria.ResponseGroup);
            }

            return null;
        }

        public async Task<CartAggregate> GetCartAsync(ShoppingCartSearchCriteria criteria, string cultureName)
        {
            if (CartAggregateBuilder.IsBuilding(out var cartAggregate))
            {
                return cartAggregate;
            }

            criteria = criteria.CloneTyped();
            criteria.CustomerId = criteria.CustomerId.EmptyToNull() ?? AnonymousUser.UserName;

            var cartSearchResult = await _shoppingCartSearchService.SearchAllAsync(criteria);
            //The null value for the Type parameter should be interpreted as a valuable parameter, and we must return a cart object with Type property that has null exactly set.
            //otherwise, for the case where the system contains carts with different Types, the resulting cart may be a random result.
            var cart = cartSearchResult.FirstOrDefault(x => criteria.Type != null || x.Type == null);
            if (cart != null)
            {
                return await InnerGetCartAggregateFromCartAsync(cart.Clone() as ShoppingCart, cultureName ?? Language.InvariantLanguage.CultureName, criteria.ResponseGroup);
            }

            return null;
        }

        public async Task<CartAggregate> GetCartAsync(ShoppingCartSearchCriteria criteria, IList<string> productsIncludeFields, string cultureName)
        {
            if (CartAggregateBuilder.IsBuilding(out var cartAggregate))
            {
                return cartAggregate;
            }

            criteria = criteria.CloneTyped();
            criteria.CustomerId = criteria.CustomerId.EmptyToNull() ?? AnonymousUser.UserName;

            var cartSearchResult = await _shoppingCartSearchService.SearchAllAsync(criteria);
            //The null value for the Type parameter should be interpreted as a valuable parameter, and we must return a cart object with Type property that has null exactly set.
            //otherwise, for the case where the system contains carts with different Types, the resulting cart may be a random result.
            var cart = cartSearchResult.FirstOrDefault(x => criteria.Type != null || x.Type == null);
            if (cart != null)
            {
                return await InnerGetCartAggregateFromCartAsync(cart.Clone() as ShoppingCart, cultureName ?? Language.InvariantLanguage.CultureName, productsIncludeFields, criteria.ResponseGroup);
            }

            return null;
        }

        public async Task<SearchCartResponse> SearchCartAsync(ShoppingCartSearchCriteria criteria)
        {
            return await SearchCartAsync(criteria, null);
        }

        public async Task<SearchCartResponse> SearchCartAsync(ShoppingCartSearchCriteria criteria, IList<string> productsIncludeFields)
        {
            ArgumentNullException.ThrowIfNull(criteria);

            var searchResult = await _shoppingCartSearchService.SearchAsync(criteria);
            var cartAggregates = await GetCartsForShoppingCartsAsync(criteria, searchResult.Results, productsIncludeFields);

            return new SearchCartResponse { Results = cartAggregates, TotalCount = searchResult.TotalCount };
        }

        public virtual async Task RemoveCartAsync(string cartId)
        {
            await _shoppingCartService.DeleteAsync(new[] { cartId }, softDelete: true);
            ClearCache(cartId);
        }

        protected virtual async Task<IList<CartAggregate>> GetCartsForShoppingCartsAsync(ShoppingCartSearchCriteria criteria, IList<ShoppingCart> carts, IList<string> productsIncludeFields, string cultureName = null)
        {
            var result = new List<CartAggregate>();

            foreach (var shoppingCart in carts)
            {
                result.Add(await InnerGetCartAggregateFromCartAsync(shoppingCart, cultureName ?? Language.InvariantLanguage.CultureName, productsIncludeFields, criteria.ResponseGroup));
            }

            return result;
        }

        protected virtual async Task<CartAggregate> InnerGetCartAggregateFromCartAsync(ShoppingCart cart, string language, string responseGroup)
        {
            return await InnerGetCartAggregateFromCartAsync(cart, language, null, responseGroup);
        }

        protected virtual async Task<CartAggregate> InnerGetCartAggregateFromCartAsync(ShoppingCart cart, string language, IList<string> productsIncludeFields, string responseGroup)
        {
            if (string.IsNullOrEmpty(cart.Id))
            {
                return await InnerGetCartAggregateFromCartNoCacheAsync(cart, language, productsIncludeFields, responseGroup);
            }

            // Normalized here rather than at the call sites: an unset group means Full, so every path that omits
            // it shares one entry instead of caching the same aggregate twice under "" and "Full".
            var cacheKey = CacheKey.With(GetType(),
                nameof(InnerGetCartAggregateFromCartAsync),
                cart.Id,
                language,
                EnumUtility.SafeParseFlags(responseGroup, CartResponseGroup.Full).ToString(),
                !productsIncludeFields.IsNullOrEmpty() ? string.Join(',', productsIncludeFields) : string.Empty);

            var result = await _platformMemoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheOptions =>
            {
                ConfigureCache(cacheOptions, cart);

                return await InnerGetCartAggregateFromCartNoCacheAsync(cart, language, productsIncludeFields, responseGroup);
            });

            return result;
        }

        protected virtual void ConfigureCache(MemoryCacheEntryOptions cacheOptions, ShoppingCart cart)
        {
            cacheOptions.AddExpirationToken(GenericCachingRegion<CartAggregate>.CreateChangeTokenForKey(cart.Id));
            cacheOptions.AddExpirationToken(GenericSearchCachingRegion<Promotion>.CreateChangeToken());
        }

        protected virtual void ClearCache(string cartId)
        {
            GenericCachingRegion<CartAggregate>.ExpireTokenForKey(cartId);
        }

        private async Task<CartAggregate> InnerGetCartAggregateFromCartNoCacheAsync(ShoppingCart cart, string language, IList<string> productsIncludeFields, string responseGroup)
        {
            ArgumentNullException.ThrowIfNull(cart);

            var storeLoadTask = _storeService.GetByIdAsync(cart.StoreId);
            var allCurrenciesLoadTask = _currencyService.GetAllCurrenciesAsync();

            await Task.WhenAll(storeLoadTask, allCurrenciesLoadTask);

            var store = storeLoadTask.Result;
            var allCurrencies = allCurrenciesLoadTask.Result;

            if (store == null)
            {
                throw new OperationCanceledException($"store with id {cart.StoreId} not found");
            }

            // Set Default Currency
            if (string.IsNullOrEmpty(cart.Currency))
            {
                cart.Currency = store.DefaultCurrency;
            }

            // Actualize Cart Language From Context
            if (!string.IsNullOrEmpty(language) && cart.LanguageCode != language)
            {
                cart.LanguageCode = language;
            }

            language = !string.IsNullOrEmpty(cart.LanguageCode) ? cart.LanguageCode : store.DefaultLanguage;
            var currency = allCurrencies.GetCurrencyForLanguage(cart.Currency, language);

            // Preload all available currencies — extras are harmless and avoid having to refresh the list on each item add.
            var itemCurrencies = allCurrencies
                .Select(x => allCurrencies.GetCurrencyForLanguage(x.Code, language))
                .ToList();

            var member = await _memberResolver.ResolveMemberByIdAsync(cart.CustomerId);
            var aggregate = _cartAggregateFactory();

            using (CartAggregateBuilder.Build(aggregate))
            {
                aggregate.ClientAmountPolicy = _options.ClientAmountPolicy;
                aggregate.GrabCart(cart, store, member, currency);

                // init cart currencies
                aggregate.AllCurrencies = itemCurrencies;

                //Load cart products explicitly if no validation is requested
                aggregate.ProductsIncludeFields = productsIncludeFields;
                aggregate.ResponseGroup = responseGroup;

                if (aggregate.ProductsIncludeFields == null || aggregate.ProductsIncludeFields.FirstOrDefault() != "__none")
                {
                    // Load products for all cart line items and their configuration items, keyed under
                    // each owning line item's currency (mixed-currency carts store the same product
                    // under multiple currency keys).
                    var productPairs = aggregate.Cart.Items.Select(x => (x.Currency, x.ProductId))
                        .Concat(aggregate.Cart.Items
                            .Where(x => !x.ConfigurationItems.IsNullOrEmpty())
                            .SelectMany(x => x.ConfigurationItems, (lineItem, configurationItem) => (lineItem.Currency, configurationItem.ProductId)))
                        .Where(x => !string.IsNullOrEmpty(x.ProductId))
                        .Distinct()
                        .ToList();

                    var products = await _cartProductsService.GetCartProductsAsync(aggregate, productPairs);
                    foreach (var product in products)
                    {
                        aggregate.CartProducts[product.Key] = product.Value;
                    }
                }

                var validator = AbstractTypeFactory<CartLineItemPriceChangedValidator>.TryCreateInstance();
                foreach (var lineItem in aggregate.LineItems)
                {
                    var cartProduct = aggregate.CartProducts[aggregate.GetCartProductKey(lineItem)];
                    if (cartProduct == null)
                    {
                        continue;
                    }

                    // validate price change
                    var lineItemContext = new CartLineItemPriceChangedValidationContext
                    {
                        LineItem = lineItem,
                        CartAggregate = aggregate,
                        CartProducts = aggregate.CartProducts,
                    };

                    var result = await validator.ValidateAsync(lineItemContext);
                    if (!result.IsValid)
                    {
                        aggregate.ValidationWarnings.AddRange(result.Errors);
                    }

                    await aggregate.SetItemFulfillmentCenterAsync(lineItem, cartProduct);
                    await aggregate.UpdateVendor(lineItem, cartProduct);
                    await aggregate.UpdateImageUrl(lineItem, cartProduct);
                    await aggregate.UpdatePrices(lineItem, cartProduct);
                    await aggregate.UpdateProductName(lineItem, cartProduct);

                    // update price for non-configured line items immediately
                    if (!lineItem.IsConfigured)
                    {
                        aggregate.SetLineItemTierPrice(cartProduct.Price, lineItem.Quantity, lineItem);
                    }
                }

                await UpdateConfiguredLineItemPrice(aggregate);

                await aggregate.RecalculateAsync();

                return aggregate;
            }
        }

        private static async Task UpdateConfiguredLineItemPrice(CartAggregate aggregate)
        {
            var configurationLineItems = aggregate.LineItems.Where(x => x.IsConfigured).ToArray();
            await aggregate.UpdateConfiguredLineItemPrice(configurationLineItems);
        }

        private async Task UpdateConfigurationFiles(ShoppingCart cart)
        {
            var fileUrls = cart.Items
                .SelectMany(x => x.GetConfigurationFileUrls())
                .Distinct()
                .ToArray();

            await _fileUploadService.SetOwnerAsync(fileUrls, ConfigurationSectionFilesScope, cart);
        }
    }
}
