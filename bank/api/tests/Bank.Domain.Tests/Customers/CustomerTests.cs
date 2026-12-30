namespace Bank.Domain.Tests.Customers;

public class CustomerTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Five_wrong_passwords_in_a_row_lock_the_sign_in_for_half_an_hour()
    {
        var customer = new Customer();
        Fail(customer, times: 4);
        customer.SignInSucceeded(); // starts the counting again
        Fail(customer, times: 4);
        Assert.False(customer.IsLocked(Now));

        Fail(customer, times: 1);

        Assert.True(customer.IsLocked(Now.AddMinutes(30).AddTicks(-1)));
        Assert.False(customer.IsLocked(Now.AddMinutes(30)));

        // After the lock the customer gets all five attempts again.
        customer.SignInFailed(Now.AddMinutes(30));
        Assert.False(customer.IsLocked(Now.AddMinutes(30)));
    }

    private static void Fail(Customer customer, int times)
    {
        for (var i = 0; i < times; i++)
        {
            customer.SignInFailed(Now);
        }
    }
}
