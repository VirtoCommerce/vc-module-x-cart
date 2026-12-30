using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.CatalogModule.Core.Model.Search;
using VirtoCommerce.CatalogModule.Core.Search;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Core.Validators;

namespace VirtoCommerce.XCart.Data.Queries;

public class GetPricesSumQueryHandler : IQueryHandler<GetPricesSumQuery, ExpPricesSum>, IQueryHandler<GetProductsPricesSumQuery, ExpPricesSum>
{
    private readonly ICartAggregateRepository _cartAggregateRepository;
    private readonly IProductConfigurationSearchService _productConfigurationSearchService;

    public GetPricesSumQueryHandler(ICartAggregateRepository cartAggregateRepository, IProductConfigurationSearchService productConfigurationSearchService)
    {
        _cartAggregateRepository = cartAggregateRepository;
        _productConfigurationSearchService = productConfigurationSearchService;
    }

    [Obsolete("Use the constructor with IProductConfigurationSearchService. Without it, productsPricesSum prices configurable products without their options.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
    public GetPricesSumQueryHandler(ICartAggregateRepository cartAggregateRepository)
        : this(cartAggregateRepository, productConfigurationSearchService: null)
    {
    }

    public async Task<ExpPricesSum> Handle(GetPricesSumQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.CartId) || request.LineItemIds.IsNullOrEmpty())
        {
            return new ExpPricesSum();
        }

        var currentCartAggregate = await _cartAggregateRepository.GetCartByIdAsync(request.CartId);
        if (currentCartAggregate == null)
        {
            return new ExpPricesSum();
        }

        // Prices are those of the cart owner, never of a user the caller names.
        request.UserId = currentCartAggregate.Cart.CustomerId;
        var tempCartAggregate = await CreateNewCartAggregateAsync(request);

        await CopyItems(currentCartAggregate, tempCartAggregate, request.LineItemIds);
        await tempCartAggregate.RecalculateAsync();

        return ToPricesSum(tempCartAggregate);
    }

    public virtual async Task<ExpPricesSum> Handle(GetProductsPricesSumQuery request, CancellationToken cancellationToken)
    {
        var tempCartAggregate = await CreateNewCartAggregateAsync(request);
        var mergedItems = (request.Items ?? [])
            .GroupBy(x => x.ProductId)
            .Select(x => new NewCartItem(x.Key, x.Sum(y => y.Quantity)))
            .ToList();
        var items = await ExcludeConfigurableProductsAsync(tempCartAggregate, mergedItems);

        await AddItemsAsync(tempCartAggregate, items);
        await tempCartAggregate.RecalculateAsync();

        return ToPricesSum(tempCartAggregate);
    }

    protected virtual Task CopyItems(CartAggregate currentCartAggregate, CartAggregate tempCartAggregate, IList<string> lineItemIds)
    {
        var items = currentCartAggregate.LineItems
            .Where(x => lineItemIds.Contains(x.Id))
            .Select(x => new NewCartItem(x.ProductId, x.Quantity) { IgnoreValidationErrors = true })
            .ToArray();

        return AddItemsAsync(tempCartAggregate, items);
    }

    protected virtual async Task<IList<NewCartItem>> ExcludeConfigurableProductsAsync(CartAggregate tempCartAggregate, IList<NewCartItem> items)
    {
        if (_productConfigurationSearchService == null || items.IsNullOrEmpty())
        {
            return items;
        }

        var criteria = AbstractTypeFactory<ProductConfigurationSearchCriteria>.TryCreateInstance();
        criteria.ProductIds = items.Select(x => x.ProductId).Distinct().ToArray();
        criteria.IsActive = true;

        var configurations = await _productConfigurationSearchService.SearchAllNoCloneAsync(criteria);
        var configurableProductIds = configurations.Select(x => x.ProductId).ToHashSet();

        foreach (var productId in criteria.ProductIds.Where(configurableProductIds.Contains))
        {
            tempCartAggregate.OperationValidationErrors.Add(CartErrorDescriber.ProductConfigurationRequiredError(nameof(CatalogProduct), productId));
        }

        return items.Where(x => !configurableProductIds.Contains(x.ProductId)).ToList();
    }

    protected virtual async Task AddItemsAsync(CartAggregate tempCartAggregate, IList<NewCartItem> items)
    {
        if (!items.IsNullOrEmpty())
        {
            var newCartItems = items
                .Select(x =>
                {
                    var newCartItem = AbstractTypeFactory<NewCartItem>.TryCreateInstance();
                    newCartItem.ProductId = x.ProductId;
                    newCartItem.Quantity = x.Quantity;
                    newCartItem.IgnoreValidationErrors = x.IgnoreValidationErrors;
                    newCartItem.IsSelectedForCheckout = true;

                    return newCartItem;
                })
                .ToArray();

            await tempCartAggregate.AddItemsAsync(newCartItems);
        }
    }

    protected virtual ExpPricesSum ToPricesSum(CartAggregate cartAggregate)
    {
        var result = AbstractTypeFactory<ExpPricesSum>.TryCreateInstance();
        result.Currency = cartAggregate.Currency;
        result.Total = cartAggregate.Cart.Total;
        result.DiscountTotal = cartAggregate.Cart.DiscountAmount;
        result.ExtendedPriceTotal = cartAggregate.CartCurrencySelectedLineItems.Sum(x => x.ExtendedPrice);
        result.Items = cartAggregate.LineItems
            .Select(x =>
            {
                var item = AbstractTypeFactory<ExpPricesSumItem>.TryCreateInstance();
                item.ProductId = x.ProductId;
                item.Quantity = x.Quantity;
                item.ListPrice = x.ListPrice;
                item.SalePrice = x.SalePrice;
                item.PlacedPrice = x.PlacedPrice;
                item.ExtendedPrice = x.ExtendedPrice;
                item.ListTotal = x.ListTotal;
                item.ShowPlacedPrice = x.IsDiscountAmountRounded;
                item.Currency = cartAggregate.Currency;

                return item;
            })
            .ToList();
        result.ValidationErrors = cartAggregate.OperationValidationErrors.OfType<CartValidationError>().ToList();

        return result;
    }

    protected virtual Task<CartAggregate> CreateNewCartAggregateAsync(GetPricesSumQuery request)
    {
        return CreateNewCartAggregateAsync(request.StoreId, request.UserId, request.OrganizationId, request.CurrencyCode, request.CultureName);
    }

    protected virtual Task<CartAggregate> CreateNewCartAggregateAsync(GetProductsPricesSumQuery request)
    {
        return CreateNewCartAggregateAsync(request.StoreId, request.UserId, request.OrganizationId, request.CurrencyCode, request.CultureName);
    }

    private Task<CartAggregate> CreateNewCartAggregateAsync(string storeId, string userId, string organizationId, string currencyCode, string cultureName)
    {
        var cart = AbstractTypeFactory<ShoppingCart>.TryCreateInstance();

        cart.Name = "default";
        cart.CustomerId = userId;
        cart.OrganizationId = organizationId;
        cart.StoreId = storeId;
        cart.LanguageCode = cultureName;
        cart.Currency = currencyCode;
        cart.Items = new List<LineItem>();
        cart.Discounts = new List<Discount>();

        return _cartAggregateRepository.GetCartForShoppingCartAsync(cart);
    }
}
