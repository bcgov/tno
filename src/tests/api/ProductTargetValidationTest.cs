using System.Text.Json;
using TNO.API.Areas.Admin.Models.Product;
using Xunit;

namespace TNO.Test.API;

/// <summary>Product requests must explicitly include a target, including the zero-valued overview target.</summary>
public class ProductTargetValidationTest
{
    /// <summary>Omitting the target cannot silently select the weekday overview.</summary>
    [Fact]
    public void MissingTargetIsRejected()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ProductModel>("{}"));
    }

    /// <summary>An explicitly selected zero target can reach the service's existence validation.</summary>
    [Fact]
    public void ExplicitZeroTargetIsAccepted()
    {
        var product = JsonSerializer.Deserialize<ProductModel>("{\"TargetProductId\":0}");
        Assert.NotNull(product);
        Assert.Equal(0, product.TargetProductId);
    }
}
