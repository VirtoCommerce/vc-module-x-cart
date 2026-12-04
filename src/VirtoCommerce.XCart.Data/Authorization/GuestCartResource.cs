using VirtoCommerce.CartModule.Core.Model;

namespace VirtoCommerce.XCart.Data.Authorization
{
    /// <summary>
    /// Authorization resource for a cart any caller may use when it is a guest cart, e.g. the guest cart merged on sign-in.
    /// </summary>
    public class GuestCartResource
    {
        public GuestCartResource(ShoppingCart cart)
        {
            Cart = cart;
        }

        public ShoppingCart Cart { get; }
    }
}
