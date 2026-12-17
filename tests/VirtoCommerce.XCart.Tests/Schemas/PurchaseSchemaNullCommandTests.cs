using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Types;
using Microsoft.AspNetCore.Authorization;
using Moq;
using VirtoCommerce.CartModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Services;
using VirtoCommerce.XCart.Core.Services;
using VirtoCommerce.XCart.Data.Schemas;
using Xunit;
using static VirtoCommerce.XCart.Core.ModuleConstants;

namespace VirtoCommerce.XCart.Tests.Schemas
{
    /// <summary>
    /// VCST-7351: a null command reaches the resolvers, because a nullable variable with a default value is accepted in a non-null position.
    /// </summary>
    public class PurchaseSchemaNullCommandTests
    {
        public static IEnumerable<object[]> CommandFieldNames()
        {
            return BuildSchema().Mutation.Fields
                .Where(x => x.Arguments?.Find(SchemaConstants.CommandName) != null)
                .Select(x => new object[] { x.Name })
                .ToList();
        }

        [Theory]
        [MemberData(nameof(CommandFieldNames))]
        public async Task Resolve_NullCommand_ThrowsValidationError(string fieldName)
        {
            // Strict mocks fail the test if anything runs before the guard
            var schema = BuildSchema();
            var field = schema.Mutation.Fields.Single(x => x.Name == fieldName);
            var context = new ResolveFieldContext
            {
                FieldDefinition = field,
                UserContext = new GraphQLUserContext(new ClaimsPrincipal(new ClaimsIdentity())),
            };

            var act = async () => await field.Resolver.ResolveAsync(context);

            var error = await act.Should().ThrowAsync<ExecutionError>();
            error.Which.Code.Should().Be(Constants.ValidationErrorCode);
        }

        private static ISchema BuildSchema()
        {
            var purchaseSchema = new PurchaseSchema(
                new Mock<IAuthorizationService>(MockBehavior.Strict).Object,
                new Mock<IShoppingCartService>(MockBehavior.Strict).Object,
                new Mock<IShoppingCartSearchService>(MockBehavior.Strict).Object,
                new Mock<IDistributedLock>(MockBehavior.Strict).Object,
                new Mock<IUserManagerCore>(MockBehavior.Strict).Object,
                new Mock<IMemberResolver>(MockBehavior.Strict).Object,
                new Mock<ICartSharingService>(MockBehavior.Strict).Object);

            var schema = new Schema { Query = new ObjectGraphType(), Mutation = new ObjectGraphType() };
            purchaseSchema.Build(schema);

            return schema;
        }
    }
}
