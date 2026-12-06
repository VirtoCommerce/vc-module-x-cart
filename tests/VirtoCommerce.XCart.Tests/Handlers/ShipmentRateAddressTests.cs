using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.ShippingModule.Core.Model;
using VirtoCommerce.ShippingModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCart.Core;
using VirtoCommerce.XCart.Core.Commands;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Commands;
using VirtoCommerce.XCart.Tests.Helpers;
using VirtoCommerce.XCart.Tests.Helpers.Stubs;
using Xunit;

namespace VirtoCommerce.XCart.Tests.Handlers
{
    /// <summary>
    /// Shipping rates of a changed shipment are evaluated for the shipment as it is being saved (address, method).
    /// </summary>
    public class ShipmentRateAddressTests : XCartMoqHelper
    {
        private const string ShippingCode = "address-rate";
        private const string ShippingOption = "standard";
        private const string OldPostalCode = "19019";
        private const string NewPostalCode = "90001";
        private const decimal OldAddressRate = 10m;
        private const decimal NewAddressRate = 40m;

        [Fact]
        public async Task Shipment_DeliveryAddressChanged_RatesAreEvaluatedForTheNewAddress()
        {
            var cartAggregate = GetCartAggregate();
            var existing = new Shipment
            {
                Id = "shipment",
                ShipmentMethodCode = ShippingCode,
                ShipmentMethodOption = ShippingOption,
                Price = OldAddressRate,
                DeliveryAddress = new Address { Key = "address", PostalCode = OldPostalCode },
            };
            cartAggregate.Cart.Shipments.Add(existing);
            var seenPostalCodes = new List<string>();

            await HandleShipmentAsync(cartAggregate, seenPostalCodes, new ExpCartShipment
            {
                Id = new Optional<string>("shipment"),
                DeliveryAddress = new Optional<ExpCartAddress>(new ExpCartAddress { PostalCode = new Optional<string>(NewPostalCode) }),
            });

            seenPostalCodes.Should().Equal(NewPostalCode);
            var shipment = cartAggregate.Cart.Shipments.Should().ContainSingle().Subject;
            shipment.DeliveryAddress.PostalCode.Should().Be(NewPostalCode);
            shipment.Price.Should().Be(NewAddressRate);
        }

        [Fact]
        public async Task Shipment_MethodChanged_RatesAreEvaluatedForTheNewMethod()
        {
            var cartAggregate = GetCartAggregate();
            cartAggregate.Cart.Shipments.Add(new Shipment { Id = "shipment", DeliveryAddress = new Address { PostalCode = NewPostalCode } });
            var seenMethodCodes = new List<string>();

            await HandleShipmentAsync(cartAggregate, [], new ExpCartShipment
            {
                Id = new Optional<string>("shipment"),
                ShipmentMethodCode = new Optional<string>(ShippingCode),
                ShipmentMethodOption = new Optional<string>(ShippingOption),
            }, seenMethodCodes);

            seenMethodCodes.Should().Equal(ShippingCode);
        }

        [Fact]
        public async Task Shipment_FailedValidation_CartKeepsTheExistingShipmentAfterRateEvaluation()
        {
            var cartAggregate = GetCartAggregate();
            var existing = new Shipment
            {
                Id = "shipment",
                ShipmentMethodCode = ShippingCode,
                ShipmentMethodOption = ShippingOption,
                Price = OldAddressRate,
                DeliveryAddress = new Address { PostalCode = OldPostalCode },
            };
            cartAggregate.Cart.Shipments.Add(existing);

            var act = () => HandleShipmentAsync(cartAggregate, [], new ExpCartShipment
            {
                Id = new Optional<string>("shipment"),
                ShipmentMethodCode = new Optional<string>("unavailable"),
                ShipmentMethodOption = new Optional<string>(ShippingOption),
            });

            await act.Should().ThrowAsync<FluentValidation.ValidationException>();
            cartAggregate.Cart.Shipments.Should().ContainSingle().Which.Should().BeSameAs(existing);
            existing.DeliveryAddress.PostalCode.Should().Be(OldPostalCode);
        }

        private CartAggregate GetCartAggregate()
        {
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ClientAmountPolicy = ClientAmountPolicy.Ignore;
            cartAggregate.Cart.IsAnonymous = true;
            cartAggregate.Cart.Shipments.Clear();

            return cartAggregate;
        }

        private static Task<CartAggregate> HandleShipmentAsync(CartAggregate cartAggregate, List<string> seenPostalCodes, ExpCartShipment shipment, List<string> seenMethodCodes = null)
        {
            var methods = new Mock<ICartAvailMethodsService>();
            methods
                .Setup(x => x.GetAvailableShippingRatesAsync(It.IsAny<CartAggregate>()))
                .ReturnsAsync((CartAggregate aggregate) =>
                {
                    var current = aggregate.Cart.Shipments.FirstOrDefault();
                    var postalCode = current?.DeliveryAddress?.PostalCode;
                    seenPostalCodes.Add(postalCode);
                    seenMethodCodes?.Add(current?.ShipmentMethodCode);

                    return new List<ShippingRate>
                    {
                        new()
                        {
                            ShippingMethod = new StubShippingMethod(ShippingCode),
                            OptionName = ShippingOption,
                            Rate = postalCode == NewPostalCode ? NewAddressRate : OldAddressRate,
                        },
                    };
                });

            var repository = new Mock<ICartAggregateRepository>();
            repository
                .Setup(x => x.GetCartByIdAsync(It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(cartAggregate);

            var handler = new AddOrUpdateCartShipmentCommandHandler(
                repository.Object,
                methods.Object,
                Mock.Of<IPickupLocationService>(),
                Mock.Of<ICustomerPreferenceService>());

            return handler.Handle(new AddOrUpdateCartShipmentCommand { CartId = cartAggregate.Cart.Id, Shipment = shipment }, CancellationToken.None);
        }
    }
}
