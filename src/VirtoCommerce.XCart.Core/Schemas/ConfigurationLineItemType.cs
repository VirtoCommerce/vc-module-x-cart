using System;
using System.Collections.Generic;
using System.Linq;
using GraphQL;
using GraphQL.DataLoader;
using GraphQL.Resolvers;
using GraphQL.Types;
using MediatR;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Schemas;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCatalog.Core.Models;
using VirtoCommerce.XCatalog.Core.Queries;
using VirtoCommerce.XCatalog.Core.Schemas;

namespace VirtoCommerce.XCart.Core.Schemas
{
    public class ConfigurationLineItemType : ExtendableGraphType<ExpConfigurationLineItem>
    {
        public ConfigurationLineItemType(
            IDataLoaderContextAccessor dataLoader,
            ICurrencyService currencyService)
        {
            Field(x => x.Id, nullable: true).Description("The unique identifier");
            Field(x => x.Text, nullable: true).Description("The text of the Text-type option");
            Field(x => x.Quantity).Description("The quantity of the option");
            Field(x => x.IsDefault).Description("Whether the option is selected by default");

            var productField = new FieldType
            {
                Name = "product",
                Type = GraphTypeExtensionHelper.GetActualType<ProductType>(),
                Resolver = new FuncFieldResolver<ExpConfigurationLineItem, IDataLoaderResult<ExpProduct>>(context =>
                {
                    if (context.Source.Item == null)
                    {
                        return null;
                    }

                    var includeFields = context.SubFields.Values.GetAllNodesPaths(context).ToArray();
                    var loader = dataLoader.Context.GetOrAddBatchLoader<string, ExpProduct>("configurationLineItems_products", async (ids) =>
                    {
                        var userId = context.GetArgumentOrValue<string>("userId") ?? context.Source.UserId;
                        var cultureName = context.GetArgumentOrValue<string>("cultureName") ?? context.Source.CultureName;
                        var storeId = context.Source.StoreId;
                        var currencyCode = context.Source.Currency.Code;

                        var request = new LoadProductsQuery
                        {
                            StoreId = storeId,
                            CurrencyCode = currencyCode,
                            UserId = userId,
                            OrganizationId = context.GetCurrentOrganizationId(),
                            ObjectIds = ids.ToArray(),
                            IncludeFields = includeFields,
                        };

                        var allCurrencies = await currencyService.GetAllCurrenciesAsync();
                        context.SetCurrencies(allCurrencies, cultureName);
                        context.UserContext.TryAdd("currencyCode", currencyCode);
                        context.UserContext.TryAdd("storeId", storeId);
                        context.UserContext.TryAdd("cultureName", cultureName);

                        var response = await context.GetMediator().Send(request);

                        return response.Products.ToDictionary(x => x.Id);
                    });
                    return loader.LoadAsync(context.Source.Item.ProductId);
                })
            };

            AddField(productField);

            Field<CurrencyType>("currency")
                .Description("Currency")
                .Resolve(context => context.Source.Currency);

            Field<MoneyType>("listPrice")
                .Description("List price")
                .Resolve(context => context.Source.Item?.ListPrice.ToMoney(context.Source.Currency));

            Field<MoneyType>("extendedPrice")
                .Description("Extended price")
                .Resolve(context => context.Source.Item?.ExtendedPrice.ToMoney(context.Source.Currency));

            Field<MoneyType>("salePrice")
                .Description("Sale price")
                .Resolve(context => context.Source.Item?.SalePrice.ToMoney(context.Source.Currency));

            Field<MoneyType>("discountAmount")
                .Description("Total discount amount")
                .Resolve(context => context.Source.Item?.DiscountAmount.ToMoney(context.Source.Currency));

            Field<MoneyType>("optionsPrice")
                .Description("Price of the selected options for one configured item, without the configurable product's own price")
                .Resolve(context => context.Source.OptionsPrice?.ToMoney(context.Source.Currency));
        }

        [Obsolete("Use the constructor without IMediator. The mediator is resolved from context.RequestServices per request.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
        public ConfigurationLineItemType(IMediator mediator, IDataLoaderContextAccessor dataLoader, ICurrencyService currencyService)
            : this(dataLoader, currencyService)
        {
        }
    }
}
