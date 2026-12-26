using OpenNest.Data;

namespace OpenNest.Desktop
{
    /// <summary>
    /// Remembers which customer Edit Nest's job number was entered for, so the box can be cleared
    /// once the customer is another one. A job number entered before any customer goes with the
    /// first one entered after it.
    /// </summary>
    public sealed class JobNumberOwner
    {
        private string customer = "";
        private string jobNumber = "";

        /// <summary>Records the job number now in the box and the customer it goes with.</summary>
        public void JobNumberChanged(string currentCustomer, string currentJobNumber)
        {
            if (currentJobNumber == jobNumber)
                return;
            customer = currentCustomer;
            jobNumber = currentJobNumber;
        }

        /// <summary>
        /// Gives a job number entered before any customer to <paramref name="currentCustomer"/>.
        /// Call it when the customer box is left, not while a name is still being typed.
        /// </summary>
        public void CustomerEntered(string currentCustomer)
        {
            if (string.IsNullOrWhiteSpace(customer))
                customer = currentCustomer;
        }

        /// <summary>
        /// Whether the job number belongs to a customer other than <paramref name="currentCustomer"/>;
        /// a change of case or spacing is the same customer.
        /// </summary>
        public bool IsAnotherCustomers(string currentCustomer) =>
            !string.IsNullOrWhiteSpace(jobNumber)
            && !string.IsNullOrWhiteSpace(customer)
            && SharedListNames.Key(customer) != SharedListNames.Key(currentCustomer);
    }
}
