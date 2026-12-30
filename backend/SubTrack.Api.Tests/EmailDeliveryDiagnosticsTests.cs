using Amazon.Runtime;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class EmailDeliveryDiagnosticsTests
{
    [Theory]
    [InlineData("AccessDeniedException", "AccessDeniedException")]
    [InlineData("MessageRejected", "MessageRejected")]
    [InlineData("SendingPausedException", "SendingPausedException")]
    [InlineData("TooManyRequestsException", "TooManyRequestsException")]
    [InlineData("unexpected-private@example.invalid", "OtherAwsServiceError")]
    [InlineData(null, "OtherAwsServiceError")]
    public void ProviderCodesAreAllowlisted(string? code, string expected)
    {
        var error = new AmazonServiceException("Sensitive recipient and code") { ErrorCode = code };
        Assert.Equal(expected, AccountRecovery.DeliveryFailureCode(error));
    }

    [Fact]
    public void NonProviderErrorsNeverExposeExceptionMessages()
    {
        Assert.Equal("DeliveryTimeout", AccountRecovery.DeliveryFailureCode(new OperationCanceledException("Sensitive")));
        Assert.Equal("TransportFailure", AccountRecovery.DeliveryFailureCode(new HttpRequestException("Sensitive")));
        Assert.Equal("UnexpectedFailure", AccountRecovery.DeliveryFailureCode(new InvalidOperationException("Sensitive")));
    }
}
