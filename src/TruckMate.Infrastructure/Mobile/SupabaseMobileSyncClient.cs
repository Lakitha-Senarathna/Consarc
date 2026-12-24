using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.DTOs.Mobile;

namespace TruckMate.Infrastructure.Mobile;

public sealed class SupabaseMobileSyncClient : IMobileSyncClient
{
    private readonly HttpClient _httpClient;
    private readonly SupabaseOptions _options;
    private readonly ILogger<SupabaseMobileSyncClient> _logger;

    public SupabaseMobileSyncClient(
        HttpClient httpClient,
        IOptions<SupabaseOptions> options,
        ILogger<SupabaseMobileSyncClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.Url))
        {
            _httpClient.BaseAddress = new Uri(_options.Url.TrimEnd('/') + "/");
        }

        if (!string.IsNullOrWhiteSpace(_options.AnonKey))
        {
            _httpClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _options.AnonKey);

            if (!_httpClient.DefaultRequestHeaders.Contains("apikey"))
            {
                _httpClient.DefaultRequestHeaders.Add("apikey", _options.AnonKey);
            }
        }
    }

    public async Task SyncTransactionAsync(
        MobileTransactionSyncDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var payload = new
        {
            p_company_access_id = _options.CompanyAccessId,
            p_company_sync_key_hash = _options.CompanySyncKeyHash,
            p_transaction_no = dto.TransactionNo,
            p_vehicle_no = dto.VehicleNo,
            p_supplier_name = dto.SupplierName,
            p_material_name = dto.MaterialName,
            p_first_weight = dto.FirstWeight,
            p_second_weight = dto.SecondWeight,
            p_net_weight = dto.NetWeight,
            p_first_weight_remark = dto.FirstWeightRemark,
            p_second_weight_remark = dto.SecondWeightRemark,
            p_operator_name = dto.OperatorName,
            p_status = dto.Status,
            p_first_weight_at = dto.FirstWeightAt,
            p_second_weight_at = dto.SecondWeightAt
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await _httpClient.PostAsync(
            "rest/v1/rpc/upsert_mobile_transaction",
            content,
            cancellationToken);

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError(
                "Supabase sync failed. StatusCode: {StatusCode}, Response: {Response}",
                response.StatusCode,
                responseBody);

            throw new InvalidOperationException(
                $"Supabase sync failed: {(int)response.StatusCode} - {responseBody}");
        }
    }
}



//using System.Net.Http;
//using System.Net.Http.Headers;
//using System.Text;
//using System.Text.Json;
//using Microsoft.Extensions.Logging;
//using Microsoft.Extensions.Options;
//using TruckMate.Application.Abstractions.Mobile;
//using TruckMate.Application.DTOs.Mobile;

//namespace TruckMate.Infrastructure.Mobile;

//public sealed class SupabaseMobileSyncClient : IMobileSyncClient
//{
//    private readonly HttpClient _httpClient;
//    private readonly SupabaseOptions _options;
//    private readonly ILogger<SupabaseMobileSyncClient> _logger;

//    public SupabaseMobileSyncClient(
//        HttpClient httpClient,
//        IOptions<SupabaseOptions> options,
//        ILogger<SupabaseMobileSyncClient> logger)
//    {
//        _httpClient = httpClient;
//        _options = options.Value;
//        _logger = logger;

//        if (!string.IsNullOrWhiteSpace(_options.Url))
//        {
//            _httpClient.BaseAddress = new Uri(_options.Url.TrimEnd('/') + "/");
//        }

//        if (!string.IsNullOrWhiteSpace(_options.AnonKey))
//        {
//            _httpClient.DefaultRequestHeaders.Authorization =
//                new AuthenticationHeaderValue("Bearer", _options.AnonKey);

//            if (!_httpClient.DefaultRequestHeaders.Contains("apikey"))
//            {
//                _httpClient.DefaultRequestHeaders.Add("apikey", _options.AnonKey);
//            }
//        }
//    }

//    public async Task SyncTransactionAsync(
//        MobileTransactionSyncDto dto,
//        CancellationToken cancellationToken = default)
//    {
//        if (!_options.Enabled)
//        {
//            return;
//        }

//        var payload = new
//        {
//            p_company_access_id = _options.CompanyAccessId,
//            p_company_sync_key_hash = _options.CompanySyncKeyHash,
//            p_transaction_no = dto.TransactionNo,
//            p_vehicle_no = dto.VehicleNo,
//            p_supplier_name = dto.SupplierName,
//            p_material_name = dto.MaterialName,
//            p_first_weight = dto.FirstWeight,
//            p_second_weight = dto.SecondWeight,
//            p_net_weight = dto.NetWeight,
//            p_first_weight_remark = dto.FirstWeightRemark,
//            p_second_weight_remark = dto.SecondWeightRemark,
//            p_operator_name = dto.OperatorName,
//            p_status = dto.Status,
//            p_first_weight_at = dto.FirstWeightAt,
//            p_second_weight_at = dto.SecondWeightAt
//        };

//        var json = JsonSerializer.Serialize(payload);
//        using var content = new StringContent(json, Encoding.UTF8, "application/json");

//        using var response = await _httpClient.PostAsync(
//            "rest/v1/rpc/upsert_mobile_transaction",
//            content,
//            cancellationToken);

//        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

//        if (!response.IsSuccessStatusCode)
//        {
//            _logger.LogError(
//                "Supabase sync failed. StatusCode: {StatusCode}, Response: {Response}",
//                response.StatusCode,
//                responseBody);

//            throw new InvalidOperationException(
//                $"Supabase sync failed: {(int)response.StatusCode} - {responseBody}");
//        }
//    }
//}