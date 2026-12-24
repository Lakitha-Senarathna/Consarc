using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.DTOs.Security;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Mappings;

public static class ApplicationMapper
{
    public static WeighTransactionDto ToDto(
        this WeighTransaction entity,
        string? supplierName = null,
        string? materialName = null,
        string? transporterName = null,
        string? operatorName = null)
    {
        return new WeighTransactionDto
        {
            Id = entity.Id,
            TransactionNumber = entity.TransactionNumber,
            VehicleNumber = entity.VehicleNumber,
            DirectionType = entity.DirectionType,
            DirectionOptionId = entity.DirectionOptionId,
            DirectionOptionName = entity.DirectionOptionName,
            Status = entity.Status,
            SupplierId = entity.SupplierId,
            MaterialId = entity.MaterialId,
            TransporterId = entity.TransporterId,
            // The name recorded with the transaction (ERP/operator supplied) wins over the master row, which for a Gate Pass
            // transaction is only an internal placeholder.
            SupplierName = entity.SupplierNameSnapshot ?? supplierName ?? string.Empty,
            MaterialName = entity.MaterialNameSnapshot ?? materialName ?? string.Empty,
            TransporterName = transporterName,
            GatePassNumber = entity.GatePassNumber,
            ErpFlow = entity.ErpFlow,
            ErpOperationCode = entity.ErpOperationCode,
            ErpDocumentKind = entity.ErpDocumentKind,
            ErpRecordNumber = entity.ErpRecordNumber,
            TransferNumber = entity.TransferNumber,
            DriverId = entity.DriverId,
            DriverName = entity.DriverName,
            JobNo = entity.JobNo,
            PurchaseOrderNumber = entity.PurchaseOrderNumber,
            BagCount = entity.BagCount,
            BagLines = entity.BagLines.Select(x => new TransactionBagLineDto(
                x.BagId, x.BagCodeSnapshot, x.BagNameSnapshot, x.Count,
                x.BagUnitWeightGrams, x.DeductionKilograms, x.IsFirstWeightLine)).ToArray(),
            FirstWeight = entity.FirstWeight,
            FirstWeightDateTimeUtc = entity.FirstWeightDateTimeUtc,
            SecondWeight = entity.SecondWeight,
            SecondWeightDateTimeUtc = entity.SecondWeightDateTimeUtc,
            NetWeight = entity.NetWeight,
            ScaleNetWeightKg = entity.BagDetail?.ScaleNetWeightKilograms ?? entity.NetWeight,
            BagDeductionKg = entity.BagDetail?.BagDeductionKilograms ?? 0m,
            FinalNetWeightKg = entity.BagDetail?.FinalNetWeightKilograms ?? entity.NetWeight,
            NetAfterBagDeductionKg = entity.BagDetail?.NetAfterBagDeductionKilograms,
            QualityDeductionMode = entity.BagDetail?.QualityDeductionMode ?? TruckMate.Domain.Enums.QualityDeductionMode.None,
            QualityDeductionPercentage = entity.BagDetail?.QualityDeductionPercentage,
            QualityDeductionQuantityKg = entity.BagDetail?.QualityDeductionQuantityKilograms,
            QualityDeductionKg = entity.BagDetail?.QualityDeductionKilograms ?? 0m,
            BagCode = entity.BagDetail?.BagCodeSnapshot,
            BagName = entity.BagDetail?.BagNameSnapshot,
            BagUnitWeightGrams = entity.BagDetail?.BagUnitWeightGrams,
            IsFirstWeightPrinted = entity.IsFirstWeightPrinted,
            IsManualEntry = entity.IsManualEntry,
            OperatorId = entity.OperatorId,
            OperatorName = operatorName,
            Remarks = entity.Remarks.Select(x => new TransactionRemarkDto
            {
                Id = x.Id,
                Text = x.Text,
                IsInitial = x.IsInitial,
                CreatedAtUtc = x.CreatedAtUtc
            }).ToList(),
            Snapshots = entity.Snapshots.Select(x => new WeightSnapshotDto
            {
                Id = x.Id,
                WeighStage = x.WeighStage,
                Cam1ImagePath = x.Cam1ImagePath,
                Cam2ImagePath = x.Cam2ImagePath,
                Cam3ImagePath = x.Cam3ImagePath,
                Cam4ImagePath = x.Cam4ImagePath
            }).ToList(),
            PrintMode = entity.PrintMode,
            PdfLogs = entity.PdfLogs.Select(x => new PdfLogDto
            {
                Id = x.Id,
                FilePath = x.FilePath,
                VersionType = x.VersionType
            }).ToList(),
        };
    }

    public static SupplierDto ToDto(this Supplier entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        Name = entity.Name,
        Address = entity.Address,
        Contact = entity.Contact,
        Source = entity.Source.ToString(),
        IsErpManaged = entity.IsErpManaged,
        IsActive = entity.IsActive
    };

    public static MaterialDto ToDto(this Material entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        Name = entity.Name,
        MaterialType = entity.MaterialType,
        Source = entity.Source.ToString(),
        IsErpManaged = entity.IsErpManaged,
        IsActive = entity.IsActive
    };

    public static TransporterDto ToDto(this Transporter entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        IsActive = entity.IsActive
    };

    public static DriverDto ToDto(this Driver entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        ContactNumber = entity.ContactNumber,
        IsActive = entity.IsActive
    };

    public static VehicleDto ToDto(this Vehicle entity) => new()
    {
        RegistrationNumber = entity.RegistrationNumber,
        TransporterId = entity.TransporterId,
        DefaultTareWeight = entity.DefaultTareWeight,
        MinAllowedWeight = entity.MinAllowedWeight,
        MaxAllowedWeight = entity.MaxAllowedWeight,
        IsActive = entity.IsActive
    };

    public static UserDto ToDto(this User entity, string roleName)
    {
        return new UserDto
        {
            Id = entity.Id,
            Username = entity.Username,
            RoleId = entity.RoleId,
            RoleName = roleName,
            IsActive = entity.IsActive
        };
    }

    public static RoleDto ToDto(this Role entity) => new()
    {
        Id = entity.Id,
        RoleName = entity.RoleName
    };

    public static PermissionDto ToDto(this Permission entity) => new()
    {
        Id = entity.Id,
        PermissionCode = entity.PermissionCode,
        DisplayName = entity.DisplayName
    };

    public static CompanyProfileDto ToDto(this CompanyProfile entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Address = entity.Address,
        Contact = entity.Contact,
        LogoPath = entity.LogoPath,
        HeaderText = entity.HeaderText,
        FooterText = entity.FooterText
    };

    public static CameraSettingDto ToDto(this CameraSetting entity) => new()
    {
        Id = entity.Id,
        CameraName = entity.CameraName,
        StreamUrl = entity.StreamUrl,
        IsActive = entity.IsActive,
        CaptureOnSave = entity.CaptureOnSave,
        CameraOrder = entity.CameraOrder
    };

    public static IndicatorSettingDto ToDto(this IndicatorSetting entity)
    {
        return new IndicatorSettingDto
        {
            IsEnabled = entity.IsEnabled,
            IndicatorType = entity.IndicatorType,
            CommunicationMode = entity.CommunicationMode,
            ProtocolProfile = entity.ProtocolProfile,

            SerialPortName = entity.SerialPortName,
            BaudRate = entity.BaudRate,
            Parity = entity.Parity,
            DataBits = entity.DataBits,
            StopBits = entity.StopBits,

            IpAddress = entity.IpAddress,
            Port = entity.Port,

            StableHoldMilliseconds = entity.StableHoldMilliseconds,
            ReadTimeoutMilliseconds = entity.ReadTimeoutMilliseconds,
            MaxReadingAgeMilliseconds = entity.MaxReadingAgeMilliseconds,
            ReconnectDelayMilliseconds = entity.ReconnectDelayMilliseconds,

            MinAllowedWeight = entity.MinAllowedWeight,
            MaxAllowedWeight = entity.MaxAllowedWeight,

            EnableRawLogging = entity.EnableRawLogging
        };
    }

    public static ServiceToggleDto ToDto(this ServiceToggle entity) => new()
    {
        Id = entity.Id,
        Feature = entity.Feature,
        IsEnabled = entity.IsEnabled
    };
}
