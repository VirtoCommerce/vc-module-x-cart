using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using FluentValidation;
using Moq;
using VirtoCommerce.CartModule.Core.Model;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.PaymentModule.Core.Model;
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
    /// Payment and shipment amounts are server-owned unless the application accepts client values (VCST-7207).
    /// </summary>
    public class ClientAmountPolicyTests : XCartMoqHelper
    {
        private const string PaymentCode = "payment-method";
        private const string ShippingCode = "shipping-method";
        private const string ShippingOption = "option";
        private const decimal MethodPrice = 15m;

        [Fact]
        public async Task Payment_Ignore_ClientPriceAmountAndCurrencyAreReplaced()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);

            await HandlePaymentAsync(cartAggregate, new ExpCartPayment
            {
                PaymentGatewayCode = new Optional<string>(PaymentCode),
                Price = new Optional<decimal>(-450m),
                Amount = new Optional<decimal>(1m),
                Currency = new Optional<string>("XXX"),
            });

            var payment = cartAggregate.Cart.Payments.Should().ContainSingle().Subject;
            payment.Price.Should().Be(MethodPrice);
            payment.DiscountAmount.Should().Be(1m);
            payment.Currency.Should().Be(cartAggregate.Cart.Currency);
            payment.Amount.Should().NotBe(1m);
        }

        [Theory]
        [InlineData(nameof(ExpCartPayment.Price))]
        [InlineData(nameof(ExpCartPayment.Amount))]
        [InlineData(nameof(ExpCartPayment.Currency))]
        public async Task Payment_Reject_ClientAmountFieldIsRefused(string field)
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Reject);
            var input = new ExpCartPayment { PaymentGatewayCode = new Optional<string>(PaymentCode) };
            switch (field)
            {
                case nameof(ExpCartPayment.Price):
                    input.Price = new Optional<decimal>(1m);
                    break;
                case nameof(ExpCartPayment.Amount):
                    input.Amount = new Optional<decimal>(1m);
                    break;
                default:
                    input.Currency = new Optional<string>("USD");
                    break;
            }

            var act = () => HandlePaymentAsync(cartAggregate, input);

            (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(x => x.ErrorCode == "CLIENT_AMOUNT_NOT_ALLOWED");
            cartAggregate.Cart.Payments.Should().BeEmpty();
        }

        [Fact]
        public async Task Payment_Reject_RequestWithoutAmountsIsAccepted()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Reject);

            await HandlePaymentAsync(cartAggregate, new ExpCartPayment { PaymentGatewayCode = new Optional<string>(PaymentCode) });

            cartAggregate.Cart.Payments.Should().ContainSingle().Which.Price.Should().Be(MethodPrice);
        }

        [Fact]
        public async Task Payment_Accept_ClientValuesAreKept()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Accept);

            await HandlePaymentAsync(cartAggregate, new ExpCartPayment
            {
                PaymentGatewayCode = new Optional<string>(PaymentCode),
                Price = new Optional<decimal>(3m),
                Amount = new Optional<decimal>(4m),
            });

            var payment = cartAggregate.Cart.Payments.Should().ContainSingle().Subject;
            payment.Price.Should().Be(3m);
            payment.Amount.Should().Be(4m);
        }

        [Fact]
        public async Task Recalculate_SinglePaymentAmountFollowsCartTotal()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);
            cartAggregate.Cart.Payments.Add(new Payment { Id = "payment", PaymentGatewayCode = PaymentCode, Amount = 1m });

            await cartAggregate.RecalculateAsync();

            cartAggregate.Cart.Total.Should().NotBe(1m);
            cartAggregate.Cart.Payments.Single().Amount.Should().Be(cartAggregate.Cart.Total);
        }

        [Fact]
        public async Task Recalculate_SeveralPayments_AmountsAddUpToCartTotal()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);
            cartAggregate.Cart.Payments.Add(new Payment { Id = "first", PaymentGatewayCode = PaymentCode, Amount = 1m });
            cartAggregate.Cart.Payments.Add(new Payment { Id = "second", PaymentGatewayCode = PaymentCode, Amount = 0m });

            await cartAggregate.RecalculateAsync();

            cartAggregate.Cart.Payments.Sum(x => x.Amount).Should().Be(cartAggregate.Cart.Total);
            cartAggregate.Cart.Payments.Should().OnlyContain(x => x.Amount >= 0);
        }

        [Fact]
        public async Task Recalculate_PaymentAboveCartTotal_IsReducedToTheTotal()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);
            cartAggregate.Cart.Payments.Add(new Payment { Id = "first", PaymentGatewayCode = PaymentCode, Amount = 1_000_000m });
            cartAggregate.Cart.Payments.Add(new Payment { Id = "second", PaymentGatewayCode = PaymentCode, Amount = 0m });

            await cartAggregate.RecalculateAsync();

            cartAggregate.Cart.Payments.First().Amount.Should().Be(cartAggregate.Cart.Total);
            cartAggregate.Cart.Payments.Last().Amount.Should().Be(0m);
        }

        [Fact]
        public async Task Recalculate_Accept_PaymentAmountsAreKept()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Accept);
            cartAggregate.Cart.Payments.Add(new Payment { Id = "first", PaymentGatewayCode = PaymentCode, Amount = 1m });

            await cartAggregate.RecalculateAsync();

            cartAggregate.Cart.Payments.Single().Amount.Should().Be(1m);
        }

        [Fact]
        public async Task Shipment_Ignore_NoMethodCode_ClientPriceIsDropped()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);

            await HandleShipmentAsync(cartAggregate, new ExpCartShipment { Price = new Optional<decimal>(-100m) });

            var shipment = cartAggregate.Cart.Shipments.Should().ContainSingle().Subject;
            shipment.Price.Should().Be(0m);
            shipment.DiscountAmount.Should().Be(0m);
        }

        [Fact]
        public async Task Shipment_Ignore_WithMethodCode_PriceComesFromRate()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Ignore);

            await HandleShipmentAsync(cartAggregate, new ExpCartShipment
            {
                ShipmentMethodCode = new Optional<string>(ShippingCode),
                ShipmentMethodOption = new Optional<string>(ShippingOption),
                Price = new Optional<decimal>(1m),
            });

            cartAggregate.Cart.Shipments.Should().ContainSingle().Which.Price.Should().Be(MethodPrice);
        }

        [Fact]
        public async Task Shipment_Reject_ClientPriceIsRefused()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Reject);

            var act = () => HandleShipmentAsync(cartAggregate, new ExpCartShipment { Price = new Optional<decimal>(-100m) });

            await act.Should().ThrowAsync<ValidationException>();
            cartAggregate.Cart.Shipments.Should().BeEmpty();
        }

        [Fact]
        public async Task Shipment_Accept_NoMethodCode_ClientPriceIsKept()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Accept);

            await HandleShipmentAsync(cartAggregate, new ExpCartShipment { Price = new Optional<decimal>(7m) });

            cartAggregate.Cart.Shipments.Should().ContainSingle().Which.Price.Should().Be(7m);
        }

        [Fact]
        public async Task Shipment_FailedValidation_LeavesExistingShipmentUnchanged()
        {
            // The aggregate is shared through the cache: a rejected change must not stay on it for the next save.
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Accept);
            var existing = new Shipment { Id = "shipment", ShipmentMethodCode = ShippingCode, ShipmentMethodOption = ShippingOption, Price = MethodPrice };
            cartAggregate.Cart.Shipments.Add(existing);

            var act = () => HandleShipmentAsync(cartAggregate, new ExpCartShipment
            {
                Id = new Optional<string>("shipment"),
                ShipmentMethodCode = new Optional<string>(ShippingCode),
                ShipmentMethodOption = new Optional<string>(ShippingOption),
                Price = new Optional<decimal>(-100m),
            });

            await act.Should().ThrowAsync<ValidationException>();
            cartAggregate.Cart.Shipments.Should().ContainSingle().Which.Should().BeSameAs(existing);
            existing.Price.Should().Be(MethodPrice);
        }

        [Fact]
        public async Task Payment_FailedValidation_LeavesExistingPaymentUnchanged()
        {
            var cartAggregate = GetCartAggregate(ClientAmountPolicy.Accept);
            var existing = new Payment { Id = "payment", PaymentGatewayCode = PaymentCode, Price = MethodPrice };
            cartAggregate.Cart.Payments.Add(existing);

            var act = () => HandlePaymentAsync(cartAggregate, new ExpCartPayment
            {
                Id = new Optional<string>("payment"),
                PaymentGatewayCode = new Optional<string>("unavailable"),
                Price = new Optional<decimal>(-100m),
            });

            await act.Should().ThrowAsync<ValidationException>();
            cartAggregate.Cart.Payments.Should().ContainSingle().Which.Should().BeSameAs(existing);
            existing.Price.Should().Be(MethodPrice);
            existing.PaymentGatewayCode.Should().Be(PaymentCode);
        }

        private CartAggregate GetCartAggregate(ClientAmountPolicy policy)
        {
            var cartAggregate = GetValidCartAggregate();
            cartAggregate.ClientAmountPolicy = policy;
            cartAggregate.Cart.Payments.Clear();
            cartAggregate.Cart.Shipments.Clear();

            return cartAggregate;
        }

        private static Mock<ICartAggregateRepository> GetRepository(CartAggregate cartAggregate)
        {
            var repository = new Mock<ICartAggregateRepository>();
            repository
                .Setup(x => x.GetCartByIdAsync(It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(cartAggregate);

            return repository;
        }

        private static Task<CartAggregate> HandlePaymentAsync(CartAggregate cartAggregate, ExpCartPayment payment)
        {
            var methods = new Mock<ICartAvailMethodsService>();
            methods
                .Setup(x => x.GetAvailablePaymentMethodsAsync(It.IsAny<CartAggregate>()))
                .ReturnsAsync(new List<PaymentMethod> { new StubPaymentMethod(PaymentCode) { Price = MethodPrice, DiscountAmount = 1m } });

            var handler = new AddOrUpdateCartPaymentCommandHandler(GetRepository(cartAggregate).Object, methods.Object);

            return handler.Handle(new AddOrUpdateCartPaymentCommand { CartId = cartAggregate.Cart.Id, Payment = payment }, CancellationToken.None);
        }

        private static Task<CartAggregate> HandleShipmentAsync(CartAggregate cartAggregate, ExpCartShipment shipment)
        {
            var methods = new Mock<ICartAvailMethodsService>();
            methods
                .Setup(x => x.GetAvailableShippingRatesAsync(It.IsAny<CartAggregate>()))
                .ReturnsAsync(new List<ShippingRate>
                {
                    new() { ShippingMethod = new StubShippingMethod(ShippingCode), OptionName = ShippingOption, Rate = MethodPrice },
                });

            var handler = new AddOrUpdateCartShipmentCommandHandler(
                GetRepository(cartAggregate).Object,
                methods.Object,
                Mock.Of<IPickupLocationService>(),
                Mock.Of<ICustomerPreferenceService>());

            return handler.Handle(new AddOrUpdateCartShipmentCommand { CartId = cartAggregate.Cart.Id, Shipment = shipment }, CancellationToken.None);
        }
    }
}
