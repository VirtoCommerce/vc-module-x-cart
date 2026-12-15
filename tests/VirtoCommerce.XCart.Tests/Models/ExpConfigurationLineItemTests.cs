using System.Collections.Generic;
using FluentAssertions;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.XCart.Core.Models;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Models
{
    public class ExpConfigurationLineItemTests
    {
        [Fact]
        public void OptionsPrice_SumsSalePriceTimesQuantityOfSelectedOptions()
        {
            var item = CreateConfiguredItem(
                new ConfigurationItem { ListPrice = 20m, SalePrice = 15m, Quantity = 2 },
                new ConfigurationItem { ListPrice = 12m, Quantity = 1 },
                new ConfigurationItem { ListPrice = 100m, Quantity = 1, SelectedForCheckout = false });

            item.OptionsPrice.Should().Be(42m);
        }

        [Fact]
        public void OptionsPrice_IsZero_WhenNoOptionIsSelected()
        {
            var item = CreateConfiguredItem();

            item.OptionsPrice.Should().Be(0m);
        }

        [Fact]
        public void OptionsPrice_IsNull_ForAnItemWithoutConfiguration()
        {
            new ExpConfigurationLineItem { Item = new LineItem() }.OptionsPrice.Should().BeNull();
            new ExpConfigurationLineItem().OptionsPrice.Should().BeNull();
        }

        private static ExpConfigurationLineItem CreateConfiguredItem(params ConfigurationItem[] configurationItems)
        {
            return new ExpConfigurationLineItem
            {
                Item = new LineItem { ConfigurationItems = new List<ConfigurationItem>(configurationItems) },
            };
        }
    }
}
