using System;
using BTCPayServer.Lightning;
using BTCPayServer.Payments.Lightning;
using BTCPayServer.Services.Invoices;
using Xunit;

namespace BTCPayServer.Tests;

[Trait("Fast", "Fast")]
public class LightningInvoiceDescriptionTests
{
    private static readonly TimeSpan Expiry = TimeSpan.FromMinutes(15);

    [Fact]
    public void UsesStoreTemplateWhenNoItemDescription()
    {
        var request = LightningLikePaymentHandler.BuildLightningInvoiceRequest(
            new InvoiceMetadata(), LightMoney.Satoshis(1000), "My store", Expiry);

        Assert.Equal("My store", request.Description);
        Assert.False(request.DescriptionHashOnly);
        Assert.Equal(LightMoney.Satoshis(1000), request.Amount);
        Assert.Equal(Expiry, request.Expiry);
    }

    [Fact]
    public void UsesItemDescriptionVerbatim()
    {
        var metadata = new InvoiceMetadata { ItemDesc = "Airtime top-up", ItemCode = "SKU-1" };
        var request = LightningLikePaymentHandler.BuildLightningInvoiceRequest(
            metadata, LightMoney.Satoshis(1000), "My store", Expiry);

        Assert.Equal("Airtime top-up", request.Description);
        Assert.False(request.DescriptionHashOnly);
    }

    [Fact]
    public void HashesItemDescriptionWithDescriptionHashItemCode()
    {
        var metadata = new InvoiceMetadata
        {
            ItemDesc = "[[\"text/plain\",\"Pay to alice\"]]",
            ItemCode = LightningLikePaymentHandler.DescriptionHashItemCode
        };
        var request = LightningLikePaymentHandler.BuildLightningInvoiceRequest(
            metadata, LightMoney.Satoshis(1000), "My store", Expiry);

        Assert.Equal(metadata.ItemDesc, request.Description);
        Assert.True(request.DescriptionHashOnly);
    }

    [Fact]
    public void IgnoresDescriptionHashItemCodeWithoutItemDescription()
    {
        var metadata = new InvoiceMetadata { ItemCode = LightningLikePaymentHandler.DescriptionHashItemCode };
        var request = LightningLikePaymentHandler.BuildLightningInvoiceRequest(
            metadata, LightMoney.Satoshis(1000), "My store", Expiry);

        Assert.Equal("My store", request.Description);
        Assert.False(request.DescriptionHashOnly);
    }

    [Fact]
    public void KeepsAmountlessRequestForTopUps()
    {
        var metadata = new InvoiceMetadata { ItemDesc = "Top-up" };
        var request = LightningLikePaymentHandler.BuildLightningInvoiceRequest(
            metadata, LightMoney.Zero, "My store", Expiry);

        Assert.Equal(LightMoney.Zero, request.Amount);
        Assert.Equal("Top-up", request.Description);
    }
}
