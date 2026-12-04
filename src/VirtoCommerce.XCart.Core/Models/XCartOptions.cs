namespace VirtoCommerce.XCart.Core.Models
{
    /// <summary>
    /// Application settings of the module, bound from the "XCart" configuration section.
    /// </summary>
    public class XCartOptions
    {
        public const string SectionName = "XCart";

        public ClientAmountPolicy ClientAmountPolicy { get; set; } = ClientAmountPolicy.Ignore;
    }
}
