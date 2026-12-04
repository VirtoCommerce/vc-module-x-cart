namespace VirtoCommerce.XCart.Core.Models
{
    /// <summary>
    /// How the cart treats payment and shipment amounts (price, amount, currency) sent by the client.
    /// </summary>
    public enum ClientAmountPolicy
    {
        /// <summary>
        /// Client values are ignored: the server sets them from the selected payment or shipping method and the cart.
        /// </summary>
        Ignore,

        /// <summary>
        /// A request that sends any of these values is rejected; the server sets them as with <see cref="Ignore"/>.
        /// </summary>
        Reject,

        /// <summary>
        /// Client values are kept (legacy behavior).
        /// </summary>
        Accept,
    }
}
