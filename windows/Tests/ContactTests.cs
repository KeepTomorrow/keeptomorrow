namespace KeepTomorrow.Tests;

public class ContactTests
{
    [Fact]
    public void ChecksTheAddressAndNameLikeTheServer()
    {
        Assert.Equal("sam@example.com", Contact.ParseEmail(" Sam@Example.com "));
        foreach (var bad in new[] { "", "sam", "sam@", "@example.com", "sam@example", "sam smith@example.com", "sam x@example.com",
            "<sam@example.com>", "sam@example.com\nx", new string('s', 250) + "@example.com" })
        {
            Assert.Null(Contact.ParseEmail(bad));
        }
        foreach (var bad in new[] { "visit spam.example", new string('x', 41), "Alex\nBuy now", "<b>Alex</b>", "R2D2" })
        {
            Assert.False(Contact.IsName(bad), bad);
        }
        foreach (var good in new[] { "", "Anne-Marie", "José", "O'Brien" }) Assert.True(Contact.IsName(good), good);
        Assert.Null(Contact.Of("sam@example.com", "R2D2"));
        Assert.Null(Contact.Of("sam@example.com", " ")?.Name);
    }

    [Fact]
    public void TheServiceTakesOnlyWhatTheAppWouldSend()
    {
        Assert.True(Contact.Of("Sam@Example.com", " Alex ")!.IsValid());
        Assert.True(Contact.Of("Sam@Example.com", " Alex ", "de")!.IsValid());
        Assert.Null(Contact.Of("sam@example.com", "Alex", "de-DE"));
        Assert.False(new Contact("sam@example.com", "Alex", Consent: true, Locale: "bad").IsValid());
        Assert.False(new Contact("sam@example.com", "Alex", Consent: false).IsValid());
        Assert.False(new Contact("Sam@example.com", null, Consent: true).IsValid());
        Assert.False(new Contact("sam@example.com\n", null, Consent: true).IsValid());
        Assert.False(new Contact("sam@example.com", "", Consent: true).IsValid());
        Assert.False(new Contact("sam@example.com", "R2D2", Consent: true).IsValid());
    }
}
