using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.XCart.Core
{
    public static class ModuleConstants
    {
        public static class SchemaConstants
        {
            public const string CommandName = "command";
        }

        public const int LineItemQualityLimit = 999999;

        /// <summary>
        /// The smallest quantity a line item or a configuration section item may have.
        /// </summary>
        public const int LineItemMinQuantity = 1;

        public static class ValidationRuleSets
        {
            public const string Default = "default";
            public const string Strict = "strict";
            public const string Items = "items";
            public const string Shipments = "shipments";
            public const string Payments = "payments";
            public const string OrderCreate = "orderCreate";
            public const string All = "*";
        }

        /// <summary>
        /// Default order for the built-in validators
        /// </summary>
        public static class ValidationOrder
        {
            public const int Core = -1000;
        }


        public static class Settings
        {
            public static class General
            {
                public const int DefaultMaxItemsPerRequest = 1000;
                public const int DefaultMaxListsPerRequest = 100;
                public const int DefaultMaxSearchPageSize = 100;

                public static SettingDescriptor IsSelectedForCheckout { get; } = new SettingDescriptor
                {
                    Name = "XPurchase.IsSelectedForCheckout",
                    ValueType = SettingValueType.Boolean,
                    GroupName = "Cart|General",
                    DefaultValue = true,
                    IsPublic = true,
                };

                public static SettingDescriptor MaxItemsPerRequest { get; } = new SettingDescriptor
                {
                    Name = "XCart.Limits.MaxItemsPerRequest",
                    ValueType = SettingValueType.PositiveInteger,
                    GroupName = "Cart|Limits",
                    DefaultValue = DefaultMaxItemsPerRequest,
                };

                public static SettingDescriptor MaxListsPerRequest { get; } = new SettingDescriptor
                {
                    Name = "XCart.Limits.MaxListsPerRequest",
                    ValueType = SettingValueType.PositiveInteger,
                    GroupName = "Cart|Limits",
                    DefaultValue = DefaultMaxListsPerRequest,
                };

                public static SettingDescriptor MaxSearchPageSize { get; } = new SettingDescriptor
                {
                    Name = "XCart.Limits.MaxSearchPageSize",
                    ValueType = SettingValueType.PositiveInteger,
                    GroupName = "Cart|Limits",
                    DefaultValue = DefaultMaxSearchPageSize,
                };

                public static IEnumerable<SettingDescriptor> AllSettings
                {
                    get
                    {
                        yield return IsSelectedForCheckout;
                        yield return MaxItemsPerRequest;
                        yield return MaxListsPerRequest;
                        yield return MaxSearchPageSize;
                    }
                }
            }

            public static IEnumerable<SettingDescriptor> StoreLevelSettings
            {
                get
                {
                    yield return General.IsSelectedForCheckout;
                }
            }
        }
    }
}
