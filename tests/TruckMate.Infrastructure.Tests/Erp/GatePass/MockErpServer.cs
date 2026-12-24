using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

public sealed class RecordedRequest
{
    public string Method { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Query { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? Authorization { get; init; }
    public string? IdempotencyKey { get; init; }

    public string Param(string name)
    {
        foreach (var pair in Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (string.Equals(Uri.UnescapeDataString(parts[0]), name, StringComparison.Ordinal))
                return Uri.UnescapeDataString(parts.Length > 1 ? parts[1] : string.Empty);
        }

        return string.Empty;
    }
}

public sealed class MockResponse
{
    public int Status { get; init; } = 200;
    public string Body { get; init; } = "{}";
    public TimeSpan Delay { get; init; }
    public int? RetryAfterSeconds { get; init; }
    public string? Location { get; init; }
}

/// <summary>
/// A tiny local HTTP server that stands in for the ERP in tests (loopback only, random port). It records every request and
/// answers from a handler, so no test ever contacts a real ERP.
/// </summary>
public sealed class MockErpServer : IDisposable
{
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    private MockErpServer(int port)
    {
        Port = port;
    }

    public int Port { get; }

    /// <summary>Base URL as it is entered in the ERP settings (includes the API prefix).</summary>
    public string BaseUrl => $"http://127.0.0.1:{Port}/api/weighbridge/v1";

    public Func<RecordedRequest, MockResponse> Handler { get; set; } = _ => new MockResponse { Status = 404 };

    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    public IEnumerable<RecordedRequest> Posts => Requests.Where(x => x.Method == "POST");

    public bool IsRunning => _listener?.IsListening == true;

    public static MockErpServer Start()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var port = Random.Shared.Next(20000, 40000);
            var server = new MockErpServer(port);
            try
            {
                server.Listen();
                return server;
            }
            catch (HttpListenerException)
            {
                server.Dispose();
            }
        }

        throw new InvalidOperationException("No free loopback port for the mock ERP.");
    }

    /// <summary>Stops answering (the ERP is "offline"). The recorded requests stay.</summary>
    public void GoOffline()
    {
        _cts?.Cancel();
        try
        {
            _listener?.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }

        _listener = null;
    }

    /// <summary>Back online on the same port.</summary>
    public void GoOnline()
    {
        if (!IsRunning)
            Listen();
    }

    private void Listen()
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        listener.Start();
        _listener = listener;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => LoopAsync(listener, token));
    }

    private async Task LoopAsync(HttpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception) when (token.IsCancellationRequested || !listener.IsListening)
            {
                return;
            }
            catch (HttpListenerException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context, token), token);
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken token)
    {
        try
        {
            string body;
            using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync(token);

            var request = new RecordedRequest
            {
                Method = context.Request.HttpMethod,
                Path = context.Request.Url!.AbsolutePath,
                Query = context.Request.Url.Query,
                Body = body,
                Authorization = context.Request.Headers["Authorization"],
                IdempotencyKey = context.Request.Headers["Idempotency-Key"]
            };
            _requests.Enqueue(request);

            var response = Handler(request);
            if (response.Delay > TimeSpan.Zero)
                await Task.Delay(response.Delay, token);

            context.Response.StatusCode = response.Status;
            context.Response.ContentType = "application/json";
            if (response.RetryAfterSeconds is int retryAfter)
                context.Response.Headers["Retry-After"] = retryAfter.ToString();
            if (response.Location is not null)
                context.Response.Headers["Location"] = response.Location;

            var bytes = Encoding.UTF8.GetBytes(response.Body);
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, token);
            context.Response.Close();
        }
        catch (Exception)
        {
            try
            {
                context.Response.Abort();
            }
            catch (Exception)
            {
            }
        }
    }

    public void Dispose() => GoOffline();
}

/// <summary>
/// A scripted stand-in for the Odoo Weighbridge API v1, following the client's guide: lookup per vehicle (collection answers
/// without next_weight and with weighbridge_no false; dispatch answers with ready_to_weigh, next_weight, warnings and
/// weighbridge_records), one record per gross, a repeated gross is safe (collection overwrites, dispatch answers
/// idempotent:true), tare must be below gross, 409 codes, 401 as plain HTML. Switches inject busy / 5xx / slow answers.
/// </summary>
public sealed class FakeOdooErp
{
    private readonly object _gate = new();
    private int _recordCounter = 30;

    public sealed class GatePassRow
    {
        public string Vehicle { get; init; } = string.Empty;
        public string GatePass { get; init; } = string.Empty;
        public string Flow { get; init; } = "collection";
        public string OperationCode { get; init; } = "incoming";
        public string? Driver { get; init; } = "K. Perera";
        public string? Partner { get; init; } = "ABC Traders";
        public string? Material { get; init; } = "Cinnamon";
        public bool ReadyToWeigh { get; set; } = true;

        /// <summary>Overrides the computed dispatch next_weight (gross / tare / select_record / null).</summary>
        public string? NextWeightOverride { get; set; }
        public bool UseNextWeightOverride { get; set; }

        public string[] Warnings { get; init; } = Array.Empty<string>();

        /// <summary>Open dispatch records that exist before any weighing (for select_record): record number, state.</summary>
        public List<(string Number, string State)> OpenRecords { get; } = new();
    }

    public sealed class RecordRow
    {
        public string Number { get; init; } = string.Empty;
        public string GatePass { get; init; } = string.Empty;
        public string State { get; set; } = "draft";
        public decimal? Gross { get; set; }
        public decimal? Tare { get; set; }
        public string? IdempotencyKey { get; init; }
    }

    public List<GatePassRow> GatePasses { get; } = new();
    public ConcurrentDictionary<string, RecordRow> Records { get; } = new();

    /// <summary>The next N gross/tare POSTs answer 409 busy.</summary>
    public int BusyResponses { get; set; }

    /// <summary>The next N gross/tare POSTs answer HTTP 429 (rate limited, Retry-After 1).</summary>
    public int RateLimitResponses { get; set; }

    /// <summary>The next N gross/tare POSTs answer HTTP 503.</summary>
    public int ServerErrors { get; set; }

    /// <summary>The next gross POST is recorded by the ERP but the answer takes this long (the client times out).</summary>
    public TimeSpan? SlowNextGross { get; set; }

    /// <summary>Counts every weight the ERP stored as NEW information (a repeat or an idempotent replay does not count).</summary>
    public int PostsAccepted { get; private set; }

    public string? ForcedPostErrorBody { get; set; }
    public int ForcedPostErrorStatus { get; set; }

    public string ApiKey { get; set; } = "mock-erp-key";

    public MockResponse Handle(RecordedRequest request)
    {
        if (request.Authorization != "Bearer " + ApiKey)
            return new MockResponse { Status = 401, Body = "<html><body><h1>Unauthorized</h1></body></html>" };

        if (request.Path.EndsWith("/ping", StringComparison.Ordinal))
        {
            return Ok("""{"success":true,"data":{"api_version":"v1","user":"Weighbridge Integration","login":"wb_api","company":"Mock Company","capabilities":{"collection":true,"dispatch":true}}}""");
        }

        if (request.Path.EndsWith("/lookup", StringComparison.Ordinal) && request.Method == "GET")
            return Lookup(request.Param("vehicle_no"), request.Param("gate_pass_no"));

        if (request.Method == "POST")
            return Post(request);

        return Error(404, "not_found", "Unknown endpoint");
    }

    /// <summary>Every lookup the ERP answered (query strings), so a test can see a reconcile check happened.</summary>
    public ConcurrentQueue<string> LookupQueries { get; } = new();

    private MockResponse Lookup(string vehicle, string gatePass)
    {
        LookupQueries.Enqueue(string.IsNullOrEmpty(gatePass) ? "vehicle_no=" + vehicle : "gate_pass_no=" + gatePass);
        var row = !string.IsNullOrEmpty(gatePass)
            ? GatePasses.FirstOrDefault(x => x.GatePass == gatePass)
            : GatePasses.FirstOrDefault(x => Canon(x.Vehicle) == Canon(vehicle));
        if (row is null)
            return Error(404, "not_found", "No active gate pass for this vehicle");

        var existing = Records.Values.Where(x => x.GatePass == row.GatePass).OrderBy(x => x.Number).ToList();
        var data = new Dictionary<string, object?>
        {
            ["flow"] = row.Flow,
            ["gate_pass_no"] = row.GatePass,
            ["vehicle_no"] = row.Vehicle,
            ["partner_name"] = row.Partner ?? (object)false,
            ["driver_name"] = row.Driver ?? (object)false,
            ["state"] = "arrived"
        };

        if (row.Flow == "collection")
        {
            data["material_category"] = row.Material ?? (object)false;
            // Collection lookup: the latest weight record of the pass, or false (Odoo's "none yet"). An untouched draft counts.
            var latest = existing.Count > 0
                ? existing[^1].Number
                : row.OpenRecords.Where(x => x.State == "draft").Select(x => x.Number).LastOrDefault();
            data["weighbridge_no"] = latest ?? (object)false;
            return Ok(JsonSerializer.Serialize(new { success = true, data }));
        }

        data["operation_code"] = row.OperationCode;
        data["ready_to_weigh"] = row.ReadyToWeigh;
        data["warnings"] = row.Warnings;
        var records = row.OpenRecords
            .Select(x => new { weighbridge_no = x.Number, state = x.State })
            .Concat(existing.Select(x => new { weighbridge_no = x.Number, state = x.State }))
            .ToList();
        data["weighbridge_records"] = records;
        data["next_weight"] = row.UseNextWeightOverride ? row.NextWeightOverride : ComputeNext(row, existing);
        return Ok(JsonSerializer.Serialize(new { success = true, data }));
    }

    private static string? ComputeNext(GatePassRow row, List<RecordRow> existing)
    {
        if (!row.ReadyToWeigh)
            return null;

        var open = row.OpenRecords.Count(x => x.State == "draft");
        if (open > 1)
            return "select_record";
        if (existing.Any(x => x.State == "first_done"))
            return "tare";
        if (existing.Count > 0 && existing.All(x => x.State == "second_done"))
            return null;
        return "gross";
    }

    private MockResponse Post(RecordedRequest request)
    {
        if (ForcedPostErrorStatus != 0)
            return new MockResponse { Status = ForcedPostErrorStatus, Body = ForcedPostErrorBody ?? "{}" };

        lock (_gate)
        {
            if (BusyResponses > 0)
            {
                BusyResponses--;
                return Error(409, "busy", "Another request is updating the same record. Retry shortly.", retryAfter: 1);
            }

            if (RateLimitResponses > 0)
            {
                RateLimitResponses--;
                return new MockResponse { Status = 429, Body = "{}", RetryAfterSeconds = 1 };
            }

            if (ServerErrors > 0)
            {
                ServerErrors--;
                return new MockResponse { Status = 503, Body = "{}", RetryAfterSeconds = 1 };
            }
        }

        using var document = JsonDocument.Parse(request.Body);
        var root = document.RootElement;
        var dispatch = request.Path.Contains("/dispatch/", StringComparison.Ordinal);
        var row = TryGet(root, "gate_pass_no") is { } passNo ? GatePasses.FirstOrDefault(x => x.GatePass == passNo) : null;

        if (row is not null && dispatch != (row.Flow == "dispatch"))
            return Error(409, "wrong_flow", "This gate pass belongs to the other flow. Use the " + (dispatch ? "/weight" : "/dispatch/weight") + " endpoints.");

        return request.Path.EndsWith("/gross", StringComparison.Ordinal)
            ? Gross(request, root, row, dispatch)
            : Tare(root, dispatch);
    }

    private MockResponse Gross(RecordedRequest request, JsonElement root, GatePassRow? row, bool dispatch)
    {
        var gatePass = TryGet(root, "gate_pass_no") ?? string.Empty;
        var gross = root.GetProperty("gross_weight").GetDecimal();
        var chosen = TryGet(root, dispatch ? "weighbridge_no" : "weight_record_no");

        lock (_gate)
        {
            RecordRow? record = null;
            if (chosen is not null)
            {
                if (!Records.TryGetValue(chosen, out record))
                {
                    var isOpenDraft = row?.OpenRecords.Any(x => x.Number == chosen && x.State == "draft") == true;
                    if (!isOpenDraft)
                        return Error(404, "not_found", "Unknown weighbridge record");

                    record = Records[chosen] = new RecordRow { Number = chosen, GatePass = gatePass, IdempotencyKey = request.IdempotencyKey };
                }
            }
            else
            {
                // Dispatch finds the pass's record; COLLECTION (per the guide) reuses only an UNTOUCHED draft, otherwise it creates a
                // NEW weight record - a gate-pass-only repeat after the first answer was lost would therefore duplicate.
                record = dispatch ? Records.Values.FirstOrDefault(x => x.GatePass == gatePass) : null;
                if (record is null && dispatch && row?.OpenRecords.Count(x => x.State == "draft") > 1)
                    return Error(409, "multiple_records", "Several open dispatch records match. Repeat with weighbridge_no.");
                var untouchedNumber = row?.OpenRecords.Where(x => x.State == "draft" && !Records.ContainsKey(x.Number)).Select(x => x.Number).FirstOrDefault();
                if (record is null && !dispatch && untouchedNumber is not null)
                    record = Records[untouchedNumber] = new RecordRow { Number = untouchedNumber, GatePass = gatePass, IdempotencyKey = request.IdempotencyKey };
            }

            if (record is not null)
            {
                if (dispatch)
                {
                    if (record.Gross == gross)
                        return RecordAnswer(record.Number, dispatch, idempotent: true);
                    if (record.Gross is not null)
                        return Error(409, "invalid_state", "Weights cannot be overwritten through the API in the dispatch flow.");
                }
                else
                {
                    if (record.Tare is not null)
                        return Error(409, "invalid_state", "The record has moved past Gross Weighed.");

                    // collection: a gross addressed to an existing record (weight_record_no) overwrites that record
                    if (record.Gross != gross)
                        PostsAccepted++;
                    record.Gross = gross;
                    record.State = "gross_done";
                    return Delayed(RecordAnswer(record.Number, dispatch));
                }

                record.Gross = gross;
                record.State = dispatch ? "first_done" : "gross_done";
                PostsAccepted++;
                return Delayed(RecordAnswer(record.Number, dispatch));
            }

            var number = (dispatch ? "WB/2026/" : "WR/2026/") + (++_recordCounter).ToString("D5");
            Records[number] = new RecordRow
            {
                Number = number, GatePass = gatePass, Gross = gross, IdempotencyKey = request.IdempotencyKey,
                State = dispatch ? "first_done" : "gross_done"
            };
            PostsAccepted++;
            return Delayed(RecordAnswer(number, dispatch));
        }
    }

    private MockResponse Tare(JsonElement root, bool dispatch)
    {
        var key = TryGet(root, "weight_record_no") ?? TryGet(root, "weighbridge_no");
        var tare = root.GetProperty("tare_weight").GetDecimal();
        lock (_gate)
        {
            if (key is null || !Records.TryGetValue(key, out var record))
                return Error(404, "not_found", "Unknown weighing record");

            if (record.Gross is null)
                return Error(409, "invalid_state", "The gross weight is not recorded yet.");

            if (dispatch && record.Tare == tare)
                return RecordAnswer(record.Number, dispatch, idempotent: true);

            if (record.Tare is not null)
                return Error(409, "invalid_state", "The tare is already recorded.");

            if (tare >= record.Gross)
                return Error(400, "bad_request", "The tare weight must be less than the gross weight.");

            record.Tare = tare;
            record.State = dispatch ? "second_done" : "tare_done";
            PostsAccepted++;
            return Ok("{\"success\":true,\"data\":{\"" + (dispatch ? "weighbridge_no" : "weight_record_no") + "\":\"" + record.Number +
                      "\",\"tare_weight\":" + tare.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + ",\"idempotent\":false}}");
        }
    }

    private MockResponse Delayed(MockResponse answer)
    {
        if (SlowNextGross is not TimeSpan delay)
            return answer;

        SlowNextGross = null;
        return new MockResponse { Status = answer.Status, Body = answer.Body, Delay = delay };
    }

    private static string? TryGet(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static MockResponse RecordAnswer(string number, bool dispatch, bool idempotent = false) =>
        Ok("{\"success\":true,\"data\":{\"" + (dispatch ? "weighbridge_no" : "weight_record_no") + "\":\"" + number +
           "\",\"idempotent\":" + (idempotent ? "true" : "false") + "}}");

    private static string Canon(string value) => new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static MockResponse Ok(string body) => new() { Status = 200, Body = body };

    private static MockResponse Error(int status, string code, string message, int? retryAfter = null) => new()
    {
        Status = status,
        Body = JsonSerializer.Serialize(new { success = false, error = new { code, message } }),
        RetryAfterSeconds = retryAfter
    };
}
