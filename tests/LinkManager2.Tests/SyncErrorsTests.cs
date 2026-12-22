using Supabase.Gotrue.Exceptions;
using System.Net.Sockets;
using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class SyncErrorsTests
{
    [Theory]
    [InlineData(0, null, SyncProblem.Offline)]
    [InlineData(408, null, SyncProblem.Offline)]
    [InlineData(429, "{\"code\":\"23505\"}", SyncProblem.Offline)]
    [InlineData(503, "<html>", SyncProblem.Offline)]
    [InlineData(500, "{\"code\":\"54000\"}", SyncProblem.Rejected)]
    [InlineData(500, "{\"code\":\"57014\"}", SyncProblem.Offline)]
    [InlineData(401, "{\"code\":\"PGRST303\"}", SyncProblem.SessionExpired)]
    [InlineData(409, "{\"code\":\"23505\",\"message\":\"duplicate key\"}", SyncProblem.DuplicateTitle)]
    [InlineData(409, "{\"code\":\"23503\"}", SyncProblem.MissingReference)]
    [InlineData(400, "{\"code\":\"23514\"}", SyncProblem.Rejected)]
    [InlineData(400, "not json", SyncProblem.Rejected)]
    [InlineData(400, "[]", SyncProblem.Rejected)]
    public void AnAnswerTellsItsProblem(int status, string? content, SyncProblem expected) =>
        Assert.Equal(expected, SyncErrors.Of(status, content));

    [Fact]
    public void ANetworkFailureInsideAnotherIsOffline() =>
        Assert.Equal(
            SyncProblem.Offline,
            SyncErrors.Of(new InvalidOperationException("outer", new SocketException()))
        );

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Unauthorized, SyncProblem.SessionExpired)]
    [InlineData(System.Net.HttpStatusCode.BadGateway, SyncProblem.Offline)]
    [InlineData(System.Net.HttpStatusCode.Forbidden, SyncProblem.Rejected)]
    public void ARefusedRequestIsNotTakenForANetworkFailure(System.Net.HttpStatusCode status, SyncProblem expected) =>
        Assert.Equal(expected, SyncErrors.Of(new HttpRequestException("refused", null, status)));

    [Theory]
    [InlineData(FailureHint.Reason.Offline, SyncProblem.Offline)]
    [InlineData(FailureHint.Reason.NetworkError, SyncProblem.Offline)]
    [InlineData(FailureHint.Reason.InvalidRefreshToken, SyncProblem.SessionExpired)]
    [InlineData(FailureHint.Reason.NoSessionFound, SyncProblem.SessionExpired)]
    public void ASessionThatCouldNotBeRenewedIsLostOnlyIfItWasRefused(FailureHint.Reason reason, SyncProblem expected) =>
        Assert.Equal(expected, SyncErrors.Of(new GotrueException("refresh", reason)));

    [Fact]
    public void AnUnknownFailureIsARefusal() =>
        Assert.Equal(SyncProblem.Rejected, SyncErrors.Of(new InvalidOperationException("bug")));
}
