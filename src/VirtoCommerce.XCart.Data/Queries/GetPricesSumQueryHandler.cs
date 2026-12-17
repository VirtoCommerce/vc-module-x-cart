using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Queries;
using VirtoCommerce.XCart.Core.Services;

namespace VirtoCommerce.XCart.Data.Queries;

public class GetPricesSumQueryHandler : IQueryHandler<GetPricesSumQuery, ExpPricesSum>
{
    private readonly ICartAggregateRepository _cartAggregateRepository;

    public GetPricesSumQueryHandler(ICartAggregateRepository cartAggregateRepository)
    {
        _cartAggregateRepository = cartAggregateRepository;
    }

    public async Task<ExpPricesSum> Handle(GetPricesSumQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.CartId))
        {
            return request.Items.IsNullOrEmpty() ? new ExpPricesSum() : await GetItemsPricesSumAsync(request);
        }

        if (request.LineItemIds.IsNullOrEmpty())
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

    protected virtual async Task<ExpPricesSum> GetItemsPricesSumAsync(GetPricesSumQuery request)
    {
        var tempCartAggregate = await CreateNewCartAggregateAsync(request);

        await AddItems(tempCartAggregate, request.Items);
        await tempCartAggregate.RecalculateAsync();

        return ToPricesSum(tempCartAggregate);
    }

    protected virtual Task CopyItems(CartAggregate currentCartAggregate, CartAggregate tempCartAggregate, IList<string> lineItemIds)
    {
        var items = currentCartAggregate.LineItems
            .Where(x => lineItemIds.Contains(x.Id))
            .Select(x => new NewCartItem(x.ProductId, x.Quantity))
            .ToArray();

        return AddItems(tempCartAggregate, items);
    }

    protected virtual async Task AddItems(CartAggregate tempCartAggregate, IList<NewCartItem> items)
    {
        if (items.Count > 0)
        {
            var newCartItems = items
                .Select(x =>
                {
                    var newCartItem = AbstractTypeFactory<NewCartItem>.TryCreateInstance();
                    newCartItem.ProductId = x.ProductId;
                    newCartItem.Quantity = x.Quantity;
                    newCartItem.IgnoreValidationErrors = true;

                    return newCartItem;
                })
                .ToArray();

            await tempCartAggregate.AddItemsAsync(newCartItems);
        }
    }

    protected virtual ExpPricesSum ToPricesSum(CartAggregate cartAggregate)
    {
        return new ExpPricesSum
        {
            Currency = cartAggregate.Currency,
            Total = cartAggregate.Cart.Total,
            DiscountTotal = cartAggregate.Cart.DiscountAmount,
            Items = cartAggregate.LineItems
                .Select(x => new ExpPricesSumItem
                {
                    ProductId = x.ProductId,
                    Quantity = x.Quantity,
                    ListPrice = x.ListPrice,
                    SalePrice = x.SalePrice,
                    PlacedPrice = x.PlacedPrice,
                    ExtendedPrice = x.ExtendedPrice,
                    Currency = cartAggregate.Currency,
                })
                .ToList(),
        };
    }

    protected virtual Task<CartAggregate> CreateNewCartAggregateAsync(GetPricesSumQuery request)
    {
        var cart = AbstractTypeFactory<ShoppingCart>.TryCreateInstance();

        cart.Name = "default";
        cart.CustomerId = request.UserId;
        cart.OrganizationId = request.OrganizationId;
        cart.StoreId = request.StoreId;
        cart.LanguageCode = request.CultureName;
        cart.Currency = request.CurrencyCode;
        cart.Items = new List<LineItem>();
        cart.Discounts = new List<Discount>();

        return _cartAggregateRepository.GetCartForShoppingCartAsync(cart);
    }
}
