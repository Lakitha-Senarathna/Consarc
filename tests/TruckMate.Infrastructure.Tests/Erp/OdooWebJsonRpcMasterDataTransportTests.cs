using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class OdooWebJsonRpcMasterDataTransportTests
{
    [Fact]
    public async Task FetchSupplier_AuthenticatesReusesCookieAndSendsConfiguredSearchRead()
    {
        var requests = new List<CapturedRequest>();
        var handler = new StubHttpMessageHandler(async request =>
        {
            requests.Add(await CapturedRequest.FromAsync(request));
            if (request.RequestUri!.AbsolutePath == "/web/session/authenticate")
            {
                var response = JsonResponse("""{"jsonrpc":"2.0","result":{"uid":42},"id":1}""");
                response.Headers.TryAddWithoutValidation("Set-Cookie", "session_id=session-secret; Path=/; HttpOnly");
                return response;
            }

            return JsonResponse("""{"jsonrpc":"2.0","result":[{"id":10606,"x_studio_reference":"90035","name":"Supplier","active":false}],"id":2}""");
        });
        var transport = CreateTransport(handler);
        var profile = CreateProfile();

        var result = await transport.FetchAsync(profile, ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.AuthenticatedUid.Should().Be(42);
        Assert.NotNull(result.Value.NormalizedRecords);
        var supplier = Assert.Single(result.Value.NormalizedRecords);
        supplier.ExternalId.Should().Be("10606");
        supplier.Code.Should().Be("90035");
        supplier.IsActive.Should().BeFalse();
        requests.Should().HaveCount(2);
        requests[1].Cookie.Should().Contain("session_id=session-secret");
        result.Value.SafeRawResponsePreview.Should().NotContain("session-secret");

        using var searchBody = JsonDocument.Parse(requests[1].Body);
        var parameters = searchBody.RootElement.GetProperty("params");
        parameters.GetProperty("model").GetString().Should().Be("res.partner");
        var domain = parameters.GetProperty("args")[0];
        domain.GetArrayLength().Should().Be(1);
        var supplierRankClause = domain[0];
        supplierRankClause.GetArrayLength().Should().Be(3);
        supplierRankClause[0].GetString().Should().Be("supplier_rank");
        supplierRankClause[1].GetString().Should().Be(">");
        supplierRankClause[2].GetInt32().Should().Be(0);
        parameters.GetProperty("kwargs").GetProperty("fields").EnumerateArray().Select(x => x.GetString())
            .Should().Equal("id", "x_studio_reference", "name", "active");
        parameters.GetProperty("kwargs").GetProperty("context").GetProperty("active_test").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task FetchMaterial_UsesMaterialModelDomainAndFields()
    {
        var requests = new List<CapturedRequest>();
        var handler = new StubHttpMessageHandler(async request =>
        {
            requests.Add(await CapturedRequest.FromAsync(request));
            if (request.RequestUri!.AbsolutePath == "/web/session/authenticate")
            {
                var response = JsonResponse("""{"jsonrpc":"2.0","result":{"uid":7}}""");
                response.Headers.TryAddWithoutValidation("Set-Cookie", "session_id=abc; Path=/");
                return response;
            }

            return JsonResponse("""{"jsonrpc":"2.0","result":[{"id":88,"default_code":"MAT-01","name":"Cinnamon","active":true}]}""");
        });

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Material);

        result.Value!.NormalizedRecords!.Single().Code.Should().Be("MAT-01");
        using var body = JsonDocument.Parse(requests[1].Body);
        body.RootElement.GetProperty("params").GetProperty("model").GetString().Should().Be("product.product");
        body.RootElement.GetProperty("params").GetProperty("args")[0].GetRawText().Should().Be("[]");
    }

    [Fact]
    public async Task FetchSupplier_WhenCodeIsJsonFalse_MapsCodeAsMissingInsteadOfFalseText()
    {
        var handler = AuthThen("""{"jsonrpc":"2.0","result":[{"id":10606,"x_studio_reference":false,"name":"Supplier","active":true}]}""");

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NormalizedRecords.Should().ContainSingle();
        result.Value.NormalizedRecords!.Single().Code.Should().BeEmpty();
        result.Value.NormalizedRecords.Single().Code.Should().NotBe("False");
    }

    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"error\":{\"code\":100,\"message\":\"Access Denied\"}}", "authentication failed")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"result\":{\"uid\":false}}", "authentication failed")]
    public async Task Authentication_InvalidResponse_ReturnsControlledFailure(string json, string expected)
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(JsonResponse(json)));

        var result = await CreateTransport(handler).TestAuthenticationAsync(CreateProfile());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().ContainEquivalentOf(expected);
        result.Error.Should().NotContain("credential-value");
    }

    [Fact]
    public async Task SearchRead_JsonRpcAccessError_ReturnsFriendlyPermissionFailure()
    {
        var handler = AuthThen("""{"jsonrpc":"2.0","error":{"code":200,"message":"Access Denied by ACL","data":{"debug":"traceback"}}}""");

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("permission to read Supplier data");
        result.Error.Should().NotContain("traceback");
    }

    [Fact]
    public async Task SearchRead_MalformedJson_ReturnsControlledFailure()
    {
        var handler = AuthThen("not-json");

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("invalid JSON-RPC response");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task SearchRead_UnauthorizedOrForbidden_ReturnsFriendlyPermissionFailure(HttpStatusCode status)
    {
        var handler = AuthThen("{}", status);

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("permission to read Supplier data");
    }

    [Fact]
    public async Task Authentication_Http500_ReturnsControlledFailure()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(JsonResponse("{}", HttpStatusCode.InternalServerError)));

        var result = await CreateTransport(handler).TestAuthenticationAsync(CreateProfile());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("HTTP 500");
        result.Error.Should().NotContain("credential-value");
    }

    [Fact]
    public async Task Fetch_InternalTimeout_ReturnsControlledTimeoutFailure()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException()));

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("timed out");
    }

    [Fact]
    public async Task Authentication_ResponseTooLarge_ReturnsControlledFailure()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(JsonResponse(new string('x', (1024 * 1024) + 1))));

        var result = await CreateTransport(handler).TestAuthenticationAsync(CreateProfile());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("maximum allowed size");
    }

    [Fact]
    public async Task Fetch_InvalidDomain_IsRejectedBeforeHttpRequest()
    {
        var requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return Task.FromResult(JsonResponse("{}"));
        });
        var profile = CreateProfile();
        profile.ConfigureOdooSupplier("res.partner", "{\"unsafe\":true}", "id", "x_studio_reference", "name", "active", true);

        var result = await CreateTransport(handler).FetchAsync(profile, ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("domain");
        requestCount.Should().Be(0);
    }

    [Fact]
    public async Task Fetch_WhenCancelled_PropagatesCancellation()
    {
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromMinutes(1), token);
            return JsonResponse("{}");
        });
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Func<Task> action = async () =>
            await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Supplier, cancellation.Token);

        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(ErpMasterDataType.Supplier, "res.partner")]
    [InlineData(ErpMasterDataType.Material, "product.product")]
    public async Task Fetch_Paging_WhenOdooHasNoRows_SendsOneRequestAndReturnsEmptyCatalog(
        ErpMasterDataType type,
        string expectedModel)
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 0, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100).FetchAsync(CreateProfile(), type);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NormalizedRecords.Should().NotBeNull();
        result.Value.NormalizedRecords.Should().BeEmpty();
        pages.Should().ContainSingle();
        pages[0].Model.Should().Be(expectedModel);
        pages[0].Limit.Should().Be(3);
        pages[0].Offset.Should().Be(0);
    }

    [Theory]
    [InlineData(ErpMasterDataType.Supplier, "res.partner")]
    [InlineData(ErpMasterDataType.Material, "product.product")]
    public async Task Fetch_Paging_WhenFirstPageIsPartial_StopsAfterOneRequest(
        ErpMasterDataType type,
        string expectedModel)
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 2, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100).FetchAsync(CreateProfile(), type);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NormalizedRecords!.Select(x => x.ExternalId).Should().Equal("1", "2");
        pages.Should().ContainSingle();
        pages[0].Model.Should().Be(expectedModel);
        pages[0].Limit.Should().Be(3);
        pages[0].Offset.Should().Be(0);
    }

    [Theory]
    [InlineData(ErpMasterDataType.Supplier)]
    [InlineData(ErpMasterDataType.Material)]
    public async Task Fetch_Paging_WhenTwoFullPagesThenEmptyPage_ReturnsAllRowsInOrder(ErpMasterDataType type)
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 6, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100).FetchAsync(CreateProfile(), type);

        result.IsSuccess.Should().BeTrue(result.Error);
        var records = result.Value!.NormalizedRecords!;
        records.Select(x => x.ExternalId).Should().Equal("1", "2", "3", "4", "5", "6");
        records.Select(x => x.SourceIndex).Should().Equal(1, 2, 3, 4, 5, 6);
        pages.Select(x => x.Offset).Should().Equal(0, 3, 6);
        pages.Select(x => x.Limit).Should().OnlyContain(x => x == 3);
    }

    [Fact]
    public async Task Fetch_Paging_WhenLastPageIsPartial_AdvancesOffsetByReturnedCountAndStops()
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 7, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100)
            .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        var records = result.Value!.NormalizedRecords!;
        records.Should().HaveCount(7);
        records.Select(x => x.ExternalId).Should().OnlyHaveUniqueItems();
        records.Select(x => x.ExternalId).Should().Equal("1", "2", "3", "4", "5", "6", "7");
        records.Select(x => x.SourceIndex).Should().Equal(1, 2, 3, 4, 5, 6, 7);
        pages.Select(x => x.Offset).Should().Equal(0, 3, 6);
        pages.Select(x => x.Limit).Should().OnlyContain(x => x == 3);
    }

    [Fact]
    public async Task Fetch_Paging_KeepsFieldsAndActiveTestContextOnEveryPage()
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 5, pages);

        var result = await CreateTransport(handler, pageSize: 2, maxTotalRecords: 100)
            .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        pages.Select(x => x.Offset).Should().Equal(0, 2, 4);
        foreach (var page in pages)
        {
            page.Fields.Should().Equal("id", "x_studio_reference", "name", "active");
            page.ActiveTest.Should().BeFalse();
        }
    }

    [Fact]
    public async Task Fetch_Paging_DefaultPageSizeIs500AndSecondPageStartsAtOffset500()
    {
        OdooWebJsonRpcMasterDataTransport.DefaultPageSize.Should().Be(500);
        OdooWebJsonRpcMasterDataTransport.DefaultMaxTotalRecords.Should().Be(10_000);
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 501, pages);

        var result = await CreateTransport(handler).FetchAsync(CreateProfile(), ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NormalizedRecords.Should().HaveCount(501);
        pages.Select(x => x.Limit).Should().Equal(500, 500);
        pages.Select(x => x.Offset).Should().Equal(0, 500);
    }

    [Fact]
    public async Task Fetch_Paging_WhenCancelledAfterFirstPage_ThrowsAndDoesNotRequestNextPage()
    {
        using var cancellation = new CancellationTokenSource();
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 10, pages, onPageServed: served =>
        {
            if (served == 1)
                cancellation.Cancel();
        });

        Func<Task> action = async () =>
            await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100)
                .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier, cancellation.Token);

        await action.Should().ThrowAsync<OperationCanceledException>();
        pages.Should().ContainSingle();
    }

    [Fact]
    public async Task Fetch_Paging_WhenSafetyCeilingIsExceeded_FailsLoudlyInsteadOfTruncating()
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 8, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 5)
            .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Value.Should().BeNull();
        result.Error.Should().Contain("maximum allowed record count of 5");
        result.Error.Should().Contain("Supplier");
        result.Error.Should().Contain("6 records");
        pages.Select(x => x.Offset).Should().Equal(0, 3);
    }

    [Fact]
    public async Task Fetch_Paging_WhenRowCountEqualsSafetyCeiling_Succeeds()
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(totalRows: 6, pages);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 6)
            .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NormalizedRecords.Should().HaveCount(6);
        pages.Select(x => x.Offset).Should().Equal(0, 3, 6);
    }

    [Fact]
    public async Task Fetch_Paging_AppliesTheResponseSizeCapToEachPage()
    {
        var pages = new List<PageRequest>();
        var handler = PagedOdoo(
            totalRows: 10,
            pages,
            oversizedResponseFromOffset: 3);

        var result = await CreateTransport(handler, pageSize: 3, maxTotalRecords: 100)
            .FetchAsync(CreateProfile(), ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("maximum allowed size");
        pages.Select(x => x.Offset).Should().Equal(0, 3);
    }

    private static OdooWebJsonRpcMasterDataTransport CreateTransport(HttpMessageHandler handler) => new(
        new FakeHttpClientFactory(handler),
        new FakeSecretProtector(),
        NullLogger<OdooWebJsonRpcMasterDataTransport>.Instance);

    private static OdooWebJsonRpcMasterDataTransport CreateTransport(
        HttpMessageHandler handler,
        int pageSize,
        int maxTotalRecords) => new(
        new FakeHttpClientFactory(handler),
        new FakeSecretProtector(),
        NullLogger<OdooWebJsonRpcMasterDataTransport>.Instance,
        pageSize,
        maxTotalRecords);

    private static StubHttpMessageHandler PagedOdoo(
        int totalRows,
        List<PageRequest> pages,
        Action<int>? onPageServed = null,
        int? oversizedResponseFromOffset = null) => new(async request =>
    {
        if (request.RequestUri!.AbsolutePath == "/web/session/authenticate")
        {
            var authResponse = JsonResponse("""{"jsonrpc":"2.0","result":{"uid":7}}""");
            authResponse.Headers.TryAddWithoutValidation("Set-Cookie", "session_id=abc; Path=/");
            return authResponse;
        }

        var captured = await CapturedRequest.FromAsync(request);
        using var body = JsonDocument.Parse(captured.Body);
        var parameters = body.RootElement.GetProperty("params");
        var kwargs = parameters.GetProperty("kwargs");
        var limit = kwargs.GetProperty("limit").GetInt32();
        var offset = kwargs.GetProperty("offset").GetInt32();
        pages.Add(new PageRequest(
            parameters.GetProperty("model").GetString()!,
            limit,
            offset,
            kwargs.GetProperty("fields").EnumerateArray().Select(x => x.GetString()!).ToArray(),
            kwargs.GetProperty("context").GetProperty("active_test").GetBoolean()));
        onPageServed?.Invoke(pages.Count);

        if (oversizedResponseFromOffset is not null && offset >= oversizedResponseFromOffset.Value)
            return JsonResponse(new string('x', (1024 * 1024) + 1));

        var count = Math.Max(0, Math.Min(limit, totalRows - offset));
        var rows = Enumerable.Range(offset + 1, count)
            .Select(id => $$"""{"id":{{id}},"x_studio_reference":"S{{id}}","default_code":"M{{id}}","name":"Item {{id}}","active":true}""");
        var joinedRows = string.Join(",", rows);
        return JsonResponse($$"""{"jsonrpc":"2.0","result":[{{joinedRows}}],"id":2}""");
    });

    private sealed record PageRequest(string Model, int Limit, int Offset, string[] Fields, bool ActiveTest);

    private static ErpIntegrationProfile CreateProfile()
    {
        var profile = ErpIntegrationProfile.Create("Odoo", true, true);
        typeof(ErpIntegrationProfile).GetProperty("Id", BindingFlags.Public | BindingFlags.Instance)!.SetValue(profile, 1);
        profile.ConfigureInboundProtocols(ErpInboundProtocol.OdooWebJsonRpc, ErpInboundProtocol.OdooWebJsonRpc);
        profile.ConfigureOdooConnection("https://odoo.example.test", "eco", "integration.user");
        profile.ConfigureOdooSupplier("res.partner", "[[\"supplier_rank\",\">\",0]]", "id", "x_studio_reference", "name", "active", true);
        profile.ConfigureOdooMaterial("product.product", "[]", "id", "default_code", "name", "active", true);
        profile.StoreEncryptedOdooCredential("protected-value");
        return profile;
    }

    private static StubHttpMessageHandler AuthThen(string searchReadJson, HttpStatusCode searchReadStatus = HttpStatusCode.OK) => new(async request =>
    {
        if (request.RequestUri!.AbsolutePath == "/web/session/authenticate")
        {
            var response = JsonResponse("""{"jsonrpc":"2.0","result":{"uid":7}}""");
            response.Headers.TryAddWithoutValidation("Set-Cookie", "session_id=abc; Path=/");
            return response;
        }

        return JsonResponse(searchReadJson, searchReadStatus);
    });

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public FakeHttpClientFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) => "protected-value";
        public string Unprotect(string protectedText)
        {
            protectedText.Should().Be("protected-value");
            return "credential-value";
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : this((request, _) => handler(request)) { }
        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _handler(request, cancellationToken);
    }

    private sealed record CapturedRequest(string Body, string? Cookie)
    {
        public static async Task<CapturedRequest> FromAsync(HttpRequestMessage request) => new(
            request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(),
            request.Headers.TryGetValues("Cookie", out var values) ? values.Single() : null);
    }
}
