using OpenNest.Desktop;

namespace OpenNest.Desktop.Tests;

public class JobNumberOwnerTests
{
    [Theory]
    [InlineData("Acme", "1001-88R", "Zenith", true)]
    [InlineData("Acme", "1001-88R", "", true)]
    [InlineData("Acme", "1001-88R", " ACME ", false)]
    [InlineData("", "1001-88R", "Acme", false)]
    [InlineData("Acme", "", "Zenith", false)]
    public void TheJobNumberIsAnotherCustomers_OnlyOnceItsOwnCustomerIsReplaced(
        string customer, string jobNumber, string newCustomer, bool expected)
    {
        var owner = new JobNumberOwner();
        owner.JobNumberChanged(customer, jobNumber);

        Assert.Equal(expected, owner.IsAnotherCustomers(newCustomer));
    }

    [Fact]
    public void AJobNumberEnteredFirst_GoesWithTheFirstCustomerEntered()
    {
        var owner = new JobNumberOwner();
        owner.JobNumberChanged("", "1001-88R");
        owner.CustomerEntered("Acme");
        owner.CustomerEntered("Zenith");

        Assert.False(owner.IsAnotherCustomers("Acme"));
        Assert.True(owner.IsAnotherCustomers("Zenith"));
    }

    [Fact]
    public void RepeatingTheSameJobNumber_KeepsItsCustomer()
    {
        var owner = new JobNumberOwner();
        owner.JobNumberChanged("Acme", "1001-88R");
        owner.JobNumberChanged("Zenith", "1001-88R");

        Assert.True(owner.IsAnotherCustomers("Zenith"));
    }
}
