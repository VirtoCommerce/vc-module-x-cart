using System;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.SystemTextJson;
using GraphQL.Types;
using Newtonsoft.Json.Linq;
using VirtoCommerce.PaymentModule.Core.Model.StoredCredentials;
using VirtoCommerce.XCart.Core.Models;
using VirtoCommerce.XCart.Core.Schemas;
using Xunit;

namespace VirtoCommerce.XCart.Tests.SavedPaymentMethods
{
    public class AddSavedPaymentMethodResultTypeTests
    {
        private const string Query = "{ result { isSuccess errorCode retryAfterSeconds requiresAction actionRedirectUrl publicParameters { key value } savedPaymentMethod { id last4 } } }";

        [Fact]
        public async Task CardToConfirm_TheResponseSaysWhereAndWithWhat()
        {
            var result = await ExecuteAsync(new AddSavedPaymentMethodResult
            {
                ErrorCode = "AUTHENTICATION_REQUIRED",
                RequiresAction = true,
                RetryAfterSeconds = 120,
                ActionRedirectUrl = "https://provider.example/3ds",
                PublicParameters = new() { ["clientSecret"] = "secret-1" },
            });

            result["requiresAction"].Value<bool>().Should().BeTrue();
            result["errorCode"].Value<string>().Should().Be("AUTHENTICATION_REQUIRED");
            result["retryAfterSeconds"].Value<int>().Should().Be(120);
            result["actionRedirectUrl"].Value<string>().Should().Be("https://provider.example/3ds");
            result["publicParameters"][0]["key"].Value<string>().Should().Be("clientSecret");
            result["publicParameters"][0]["value"].Value<string>().Should().Be("secret-1");
            result["savedPaymentMethod"].Type.Should().Be(JTokenType.Null);
        }

        [Fact]
        public async Task SavedCard_IsInTheResponse()
        {
            var result = await ExecuteAsync(new AddSavedPaymentMethodResult { IsSuccess = true, SavedPaymentMethod = new StoredPaymentMethod { Id = "card-1", Last4 = "4242" } });

            result["isSuccess"].Value<bool>().Should().BeTrue();
            result["savedPaymentMethod"]["id"].Value<string>().Should().Be("card-1");
            result["savedPaymentMethod"]["last4"].Value<string>().Should().Be("4242");
        }

        private static async Task<JToken> ExecuteAsync(AddSavedPaymentMethodResult result)
        {
            var query = new ObjectGraphType { Name = "Query" };
            query.Field<AddSavedPaymentMethodResultType>("result").Resolve(_ => result);
            using var schema = new Schema(new ActivatorServiceProvider()) { Query = query };

            var json = await schema.ExecuteAsync(options => options.Query = Query);

            var response = JObject.Parse(json);
            response["errors"].Should().BeNull();
            return response["data"]["result"];
        }

        private sealed class ActivatorServiceProvider : IServiceProvider
        {
            public object GetService(Type serviceType)
            {
                return serviceType.IsAbstract || serviceType.IsInterface ? null : Activator.CreateInstance(serviceType);
            }
        }
    }
}
