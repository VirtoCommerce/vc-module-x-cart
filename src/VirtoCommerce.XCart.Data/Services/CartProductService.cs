using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MediatR;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Services;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.PricingModule.Core.Services;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.Xapi.Core.Services;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCatalog.Core.Queries;

namespace VirtoCommerce.XCart.Data.Services
{
    public class CartProductService : ICartProductService, ICartProductsLoaderService
    {
        private readonly IItemService _productService;
        private readonly IInventorySearchService _inventorySearchService;
        private readonly IPricingEvaluatorService _pricingEvaluatorService;
        private readonly IXCartMapper _mapper;
        private readonly ILoadUserToEvalContextService _loadUserToEvalContextService;
        private readonly IMediator _mediator;

        /// <summary>
        /// Default response group
        /// </summary>
        protected virtual ItemResponseGroup ResponseGroups => ItemResponseGroup.ItemAssets | ItemResponseGroup.ItemInfo | ItemResponseGroup.Outlines | ItemResponseGroup.Seo;
        protected virtual string[] IncludeFields => new string[]
        {
            "__object",
            "price",
            "availabilityData",
            "images",
            "properties",
            "description",
            "slug",
            "outlines"
        };

        /// <summary>
        /// Default page size for pagination
        /// </summary>
        protected virtual int DefaultPageSize => 50;

        public CartProductService(IItemService productService,
            IInventorySearchService inventoryService,
            IPricingEvaluatorService pricingEvaluatorService,
            IXCartMapper mapper,
            ILoadUserToEvalContextService loadUserToEvalContextService,
            IMediator mediator)
        {
            _productService = productService;
            _inventorySearchService = inventoryService;
            _pricingEvaluatorService = pricingEvaluatorService;
            _mapper = mapper;
            _loadUserToEvalContextService = loadUserToEvalContextService;
            _mediator = mediator;
        }

        /// <summary>
        /// Load <see cref="CartProduct"/>s with all dependencies
        /// </summary>
        /// <param name="aggregate">Cart aggregate</param>
        /// <param name="ids">Product ids</param>
        /// <returns>List of <see cref="CartProduct"/>s</returns>
        public async Task<IList<CartProduct>> GetCartProductsByIdsAsync(CartAggregate aggregate, IList<string> ids)
        {
            if (aggregate is null || ids.IsNullOrEmpty())
            {
                return [];
            }

            var cartProducts = await GetCartProductsAsync(ids, aggregate.Store.Id, aggregate.Cart.Currency, aggregate.Cart.CustomerId, GetOrganizationId(aggregate), GetIncludeFields(aggregate.ProductsIncludeFields));

            var productsToLoadDependencies = cartProducts.Where(x => x.LoadDependencies).ToList();
            if (productsToLoadDependencies.Count != 0)
            {
                await Task.WhenAll(LoadDependencies(aggregate, productsToLoadDependencies));
            }

            return cartProducts;
        }

        public async Task<IDictionary<string, CartProduct>> GetCartProductsAsync(CartAggregate aggregate, IList<(string CurrencyCode, string ProductId)> currencyProductIdPairs)
        {
            var result = new Dictionary<string, CartProduct>();

            var productIdsByCurrency = currencyProductIdPairs
                .GroupBy(x => !x.CurrencyCode.IsNullOrEmpty() ? x.CurrencyCode : aggregate.Currency.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ProductId).Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);

            foreach (var (currencyCode, productIds) in productIdsByCurrency)
            {
                var cartProducts = await GetCartProductsAsync(productIds, aggregate.Store.Id, currencyCode, aggregate.Cart.CustomerId, GetOrganizationId(aggregate), GetIncludeFields(aggregate.ProductsIncludeFields));

                var productsToLoadDependencies = cartProducts.Where(x => x.LoadDependencies).ToList();
                if (productsToLoadDependencies.Count != 0)
                {
                    await Task.WhenAll(LoadDependencies(aggregate, productsToLoadDependencies));
                }

                //Populate aggregate.CartProducts with the products data, keyed by productId + currency
                foreach (var cartProduct in cartProducts)
                {
                    result[aggregate.GetCartProductKey(cartProduct.Id, currencyCode)] = cartProduct;
                }
            }

            return result;
        }

        /// <summary>
        /// Load <see cref="CartProduct"/>s with all dependencies
        /// </summary>
        /// <param name="request">Request</param>
        /// <returns>List of <see cref="CartProduct"/>s</returns>
        public async Task<IList<CartProduct>> GetCartProductsAsync(CartProductsRequest request)
        {
            if (request is null || request.ProductIds.IsNullOrEmpty())
            {
                return [];
            }

            var cartProducts = await LoadCartProductsAsync(
                request.ProductIds,
                request.Store != null ? request.Store.Id : request.StoreId,
                request.Currency != null ? request.Currency.Code : request.CurrencyCode,
                request.UserId,
                request.OrganizationId,
                request.ProductsIncludeFields ?? IncludeFields,
                request.EvaluatePromotions);

            var productsToLoadDependencies = cartProducts.Where(x => x.LoadDependencies).ToList();
            if (productsToLoadDependencies.Count != 0)
            {
                await Task.WhenAll(LoadDependencies(request, productsToLoadDependencies));
            }

            return cartProducts;
        }

        /// <summary>
        /// For cases where the buyer is not the organization the cart belongs to.
        /// </summary>
        protected virtual string GetOrganizationId(CartAggregate aggregate)
        {
            return aggregate.Cart.OrganizationId;
        }

        /// <summary>
        /// Load <see cref="CatalogProduct"/>s
        /// </summary>
        /// <param name="ids">Product ids</param>
        /// <returns>List of <see cref="CatalogProduct"/>s</returns>
        protected virtual Task<IList<CatalogProduct>> GetProductsByIdsAsync(IList<string> ids)
        {
            return _productService.GetAsync(ids, ResponseGroups.ToString());
        }


        /// <summary>
        /// Map all <see cref="CatalogProduct"/> to <see cref="CartProduct"/>
        /// </summary>
        /// <returns>List of <see cref="CartProduct"/>s</returns>
        protected virtual async Task<List<CartProduct>> GetCartProductsAsync(IList<string> ids, string storeId, string currencyCode, string userId, string organizationId, IList<string> includeFields)
        {
            // EvaluatePromotions = false - Promotions will be applied on the line item level
            var result = await LoadCartProductsAsync(ids, storeId, currencyCode, userId, organizationId, includeFields, false);
            return result;
        }

        protected virtual async Task<List<CartProduct>> LoadCartProductsAsync(IList<string> ids, string storeId, string currencyCode, string userId, string organizationId, IList<string> includeFields, bool evaluatePromotions)
        {
            var productsQuery = new LoadProductsQuery
            {
                UserId = userId,
                OrganizationId = organizationId,
                StoreId = storeId,
                CurrencyCode = currencyCode,
                ObjectIds = ids,
                IncludeFields = includeFields,
                EvaluatePromotions = evaluatePromotions,
            };

            var response = await _mediator.Send(productsQuery);
            var result = response.Products.Select(x => new CartProduct(x)).ToList();

            return result;
        }

        /// <summary>
        /// Load all properties for <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="aggregate">Cart aggregate</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        /// <returns>List of <see cref="Task"/>s</returns>
        protected virtual List<Task> LoadDependencies(CartAggregate aggregate, List<CartProduct> products) => new List<Task>
        {
            ApplyInventoriesToCartProductAsync(aggregate, products),
            ApplyPricesToCartProductAsync(aggregate, products)
        };

        /// <summary>
        /// Load all properties for <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="request">Request</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        /// <returns>List of <see cref="Task"/>s</returns>
        protected virtual List<Task> LoadDependencies(CartProductsRequest request, List<CartProduct> products)
        {
            var result = new List<Task>();

            if (request.LoadInventory)
            {
                result.Add(ApplyInventoriesToCartProductAsync(request, products));
            }

            if (request.LoadPrice)
            {
                result.Add(ApplyPricesToCartProductAsync(request, products));
            }

            return result;
        }

        /// <summary>
        /// Load inventories and apply them to <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="aggregate">Cart aggregate</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        protected virtual Task ApplyInventoriesToCartProductAsync(CartAggregate aggregate, List<CartProduct> products)
        {
            return ApplyInventoriesToCartProductsAsync(products, aggregate.Store);
        }

        /// <summary>
        /// Load inventories and apply them to <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="request">Request</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        protected virtual Task ApplyInventoriesToCartProductAsync(CartProductsRequest request, List<CartProduct> products)
        {
            return ApplyInventoriesToCartProductsAsync(products, request.Store);
        }

        /// <summary>
        /// Load inventories and apply them to <see cref="CartProduct"/>s
        /// </summary>
        protected virtual async Task ApplyInventoriesToCartProductsAsync(IList<CartProduct> products, Store store)
        {
            if (products.IsNullOrEmpty())
            {
                return;
            }

            var searchCriteria = AbstractTypeFactory<InventorySearchCriteria>.TryCreateInstance();
            searchCriteria.ProductIds = products.Select(x => x.Id).ToArray();
            searchCriteria.Take = DefaultPageSize;

            var inventories = await _inventorySearchService.SearchAllAsync(searchCriteria);

            foreach (var cartProduct in products)
            {
                cartProduct.ApplyInventories(inventories, store);
            }
        }

        /// <summary>
        /// Evaluate prices and apply them to <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="aggregate">Cart aggregate</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        protected virtual async Task ApplyPricesToCartProductAsync(CartAggregate aggregate, List<CartProduct> products)
        {
            if (aggregate is null || products.IsNullOrEmpty())
            {
                return;
            }

            // There was a call to pipeline execution and stack overflow comes as a result of infinite cart getting,
            // because the LoadCartToEvalContextMiddleware catches pipeline execution.
            // Replaced to direct mapping.
            var pricesEvalContext = _mapper.ToPriceEvaluationContext(aggregate);
            pricesEvalContext.ProductIds = products.Select(x => x.Id).ToArray();

            await _loadUserToEvalContextService.SetShopperDataFromMember(pricesEvalContext, pricesEvalContext.CustomerId);
            await _loadUserToEvalContextService.SetShopperDataFromOrganization(pricesEvalContext, pricesEvalContext.OrganizationId);

            var evalPricesTask = await _pricingEvaluatorService.EvaluateProductPricesAsync(pricesEvalContext);

            foreach (var cartProduct in products)
            {
                cartProduct.ApplyPrices(evalPricesTask, aggregate.Currency);
            }
        }

        /// <summary>
        /// Evaluate prices and apply them to <see cref="CartProduct"/>s
        /// </summary>
        /// <param name="request">Request</param>
        /// <param name="products">List of <see cref="CartProduct"/>s</param>
        protected virtual async Task ApplyPricesToCartProductAsync(CartProductsRequest request, List<CartProduct> products)
        {
            if (request is null || request.Currency is null || products.IsNullOrEmpty())
            {
                return;
            }

            // There was a call to pipeline execution and stack overflow comes as a result of infinite cart getting,
            // because the LoadCartToEvalContextMiddleware catches pipeline execution.
            // Replaced to direct mapping.
            var pricesEvalContext = _mapper.ToPriceEvaluationContext(request);
            pricesEvalContext.ProductIds = products.Select(x => x.Id).ToArray();

            await _loadUserToEvalContextService.SetShopperDataFromMember(pricesEvalContext, pricesEvalContext.CustomerId);

            var evalPricesTask = await _pricingEvaluatorService.EvaluateProductPricesAsync(pricesEvalContext);

            foreach (var cartProduct in products)
            {
                cartProduct.ApplyPrices(evalPricesTask, request.Currency);
            }
        }

        private List<string> GetIncludeFields(IList<string> includeFields)
        {
            return new List<string>(IncludeFields).Union(includeFields ?? []).ToList();
        }
    }
}
