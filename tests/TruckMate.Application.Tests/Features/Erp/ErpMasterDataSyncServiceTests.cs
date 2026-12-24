using System.Reflection;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpMasterDataSyncServiceTests
{
    private static readonly DateTime NowUtc = new(2026, 7, 27, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task PreviewAsync_WhenUserIsOperator_IsAllowedWithoutConfigurationAccess()
    {
        var fixture = new Fixture(roleId: 4);
        SetupNormalizedSupplierPreview(fixture, Array.Empty<ErpMasterDataRecordDto>(), Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        fixture.ProfileRepository.Verify(x => x.GetActiveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PreviewAsync_WhenUserIsEmbeddedSuperAdmin_IsAllowed()
    {
        var fixture = new Fixture(roleId: -1);
        SetupNormalizedSupplierPreview(fixture, Array.Empty<ErpMasterDataRecordDto>(), Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task PreviewAsync_WhenUserIsAdmin_IsAllowed()
    {
        var fixture = new Fixture(roleId: 2);
        SetupNormalizedSupplierPreview(fixture, Array.Empty<ErpMasterDataRecordDto>(), Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task PreviewAsync_ForNewInactiveOdooSupplier_SkipsInsert()
    {
        var fixture = new Fixture();
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto { SourceIndex = 1, ExternalId = "10606", Code = "90035", Name = "Inactive Supplier", IsActive = false }
        ], Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.InsertCount.Should().Be(0);
        result.Value.SkipCount.Should().Be(1);
        result.Value.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Skip);
    }

    [Fact]
    public async Task PreviewAsync_ForExistingActiveErpSupplierThatIsInactiveRemotely_ProposesDeactivate()
    {
        var fixture = new Fixture();
        var existing = Supplier.CreateErp("90035", "Supplier", "10606", true, NowUtc);
        SetId(existing, 10);
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto { SourceIndex = 1, ExternalId = "10606", Code = "90035", Name = "Supplier", IsActive = false }
        ], [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Deactivate);
    }

    [Fact]
    public async Task PreviewAsync_ForExistingInactiveErpSupplierThatIsActiveRemotely_ProposesReactivate()
    {
        var fixture = new Fixture();
        var existing = Supplier.CreateErp("90035", "Supplier", "10606", false, NowUtc);
        SetId(existing, 10);
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto { SourceIndex = 1, ExternalId = "10606", Code = "90035", Name = "Supplier", IsActive = true }
        ], [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Reactivate);
    }

    [Fact]
    public async Task PreviewAsync_WhenExistingErpSupplierIsAbsent_DoesNotDeactivateIt()
    {
        var fixture = new Fixture();
        var existing = Supplier.CreateErp("90035", "Supplier", "10606", true, NowUtc);
        SetupNormalizedSupplierPreview(fixture, Array.Empty<ErpMasterDataRecordDto>(), [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.DeactivateCount.Should().Be(0);
        result.Value.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task PreviewAsync_PrefersExternalIdMatchWhenRemoteCodeChanges()
    {
        var fixture = new Fixture();
        var existing = Supplier.CreateErp("OLD-CODE", "Supplier", "10606", true, NowUtc);
        SetId(existing, 10);
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto { SourceIndex = 1, ExternalId = "10606", Code = "NEW-CODE", Name = "Supplier", IsActive = true }
        ], [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ExistingLocalId.Should().Be(10);
        result.Value.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Update);
    }

    [Fact]
    public async Task PreviewAsync_ForNewSupplier_StoresPreviewRunWithoutChangingMasterData()
    {
        var fixture = new Fixture();
        var profile = CreateActiveProfile();
        fixture.ProfileRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        fixture.Client
            .Setup(x => x.FetchSuppliersAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = 1,
                EndpointUrl = "https://example.test/suppliers",
                ResponseMappingJson = SupplierMapping,
                RawJson = """[{"id":"odoo-1","supplier_code":"SUP001","supplier_name":"Demo Supplier","active":true}]""",
                SafeRawResponsePreview = """[{"supplier_code":"SUP001"}]""",
                StatusCode = 200,
                DurationMilliseconds = 42
            }));
        fixture.SupplierRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Supplier>());
        fixture.SupplierRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.InsertCount.Should().Be(1);
        result.Value.Items.Single().SourceIndex.Should().Be(1);
        result.Value.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Insert);
        fixture.SupplierRepository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.SyncRunRepository.Verify(x => x.AddAsync(It.Is<ErpMasterDataSyncRun>(run =>
            run.MasterDataType == ErpMasterDataType.Supplier &&
            run.Status == ErpMasterDataSyncStatus.Previewed &&
            run.Items.Single().SourceIndex == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PreviewAsync_WhenExternalIdAndCodePointToDifferentRows_MarksConflict()
    {
        var fixture = new Fixture();
        var profile = CreateActiveProfile();
        var externalMatch = Supplier.CreateErp("SUPOLD", "Old ERP Supplier", "odoo-1", true, NowUtc);
        var codeMatch = Supplier.CreateLocal("SUP001", "Local Supplier", null, null);
        SetId(externalMatch, 10);
        SetId(codeMatch, 11);
        fixture.ProfileRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        fixture.Client
            .Setup(x => x.FetchSuppliersAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = 1,
                EndpointUrl = "https://example.test/suppliers",
                ResponseMappingJson = SupplierMapping,
                RawJson = """[{"id":"odoo-1","supplier_code":"SUP001","supplier_name":"Demo Supplier","active":true}]""",
                SafeRawResponsePreview = "{}",
                StatusCode = 200,
                DurationMilliseconds = 10
            }));
        fixture.SupplierRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { codeMatch });
        fixture.SupplierRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { externalMatch });

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        var item = result.Value!.Items.Single();
        item.ProposedAction.Should().Be(ErpMasterDataItemAction.Conflict);
        item.ExistingLocalId.Should().Be(11);
        item.Reason.Should().Contain("external ID matches one supplier");
    }

    [Fact]
    public async Task CommitAsync_WhenConflictIsConverted_UpdatesLocalSupplierInsideTransaction()
    {
        var fixture = new Fixture();
        var run = ErpMasterDataSyncRun.Start(ErpMasterDataType.Supplier, 1, 2, "admin", null, SupplierMapping, NowUtc);
        var item = ErpMasterDataSyncItem.Create(
            ErpMasterDataItemAction.Conflict,
            1,
            "odoo-1",
            "SUP001",
            "Demo Supplier",
            null,
            true,
            7,
            MasterDataSource.Local,
            "Local Supplier",
            "A local record already uses this code.",
            NowUtc);
        run.AddItem(item);
        run.MarkPreviewed(1, 1, 0, 0, 0, 0, 0, 1, 0, 5, NowUtc);
        var existing = Supplier.CreateLocal("SUP001", "Local Supplier", null, null);
        SetId(existing, 7);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        fixture.SupplierRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { existing });
        fixture.SupplierRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Supplier>());
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var result = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25,
            ConflictResolutions = new[]
            {
                new ErpMasterDataConflictResolutionDto
                {
                    NormalizedCode = "SUP001",
                    Resolution = ErpMasterDataConflictResolution.ConvertLocalToErpManaged
                }
            }
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.UpdatedCount.Should().Be(1);
        existing.IsErpManaged.Should().BeTrue();
        existing.Source.Should().Be(MasterDataSource.Erp);
        existing.ExternalId.Should().Be("odoo-1");
        existing.Name.Should().Be("Demo Supplier");
        fixture.UnitOfWork.Verify(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CommitAsync_WithTenValidAndTwoInvalidRows_ImportsValidRowsAndCompletesWithWarnings()
    {
        var fixture = new Fixture(roleId: -1);
        var records = Enumerable.Range(1, 10)
            .Select(index => new ErpMasterDataRecordDto
            {
                SourceIndex = index,
                ExternalId = index.ToString(),
                Code = $"SUP{index:000}",
                Name = $"Supplier {index:000}",
                IsActive = true
            })
            .Concat(
            [
                new ErpMasterDataRecordDto { SourceIndex = 11, ExternalId = "11", Code = string.Empty, Name = "Missing Code" },
                new ErpMasterDataRecordDto { SourceIndex = 12, ExternalId = "12", Code = "SUP012", Name = string.Empty }
            ])
            .ToArray();
        ErpMasterDataSyncRun? persistedRun = null;
        SetupNormalizedSupplierPreview(fixture, records, Array.Empty<Supplier>());
        fixture.SyncRunRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpMasterDataSyncRun>(), It.IsAny<CancellationToken>()))
            .Callback<ErpMasterDataSyncRun, CancellationToken>((run, _) => persistedRun = run)
            .Returns(Task.CompletedTask);

        var preview = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        preview.IsSuccess.Should().BeTrue(preview.Error);
        preview.Value!.InsertCount.Should().Be(10);
        preview.Value.InvalidCount.Should().Be(2);
        preview.Value.CanCommit.Should().BeTrue();
        persistedRun.Should().NotBeNull();
        SetId(persistedRun!, 25L);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(persistedRun);
        fixture.SupplierRepository
            .Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var commit = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25
        });

        commit.IsSuccess.Should().BeTrue(commit.Error);
        commit.Value!.InsertedCount.Should().Be(10);
        commit.Value.InvalidCount.Should().Be(2);
        commit.Value.Status.Should().Be(ErpMasterDataSyncStatus.CompletedWithWarnings);
        commit.Value.Warnings.Should().ContainSingle(x => x.Contains("2 invalid ERP records"));
        fixture.SupplierRepository.Verify(
            x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()),
            Times.Exactly(10));
        fixture.MasterDataCache.Verify(
            x => x.RefreshSuppliersAsync(CancellationToken.None),
            Times.Once);
        persistedRun!.Items.Where(x => x.Action == ErpMasterDataItemAction.Invalid)
            .Should().HaveCount(2)
            .And.OnlyContain(x => !string.IsNullOrWhiteSpace(x.Reason));
    }

    [Theory]
    [InlineData("", "Supplier", "Supplier Code is missing.")]
    [InlineData("SUP001", "", "Supplier Name is missing.")]
    public async Task PreviewAsync_WhenRequiredSupplierTextIsMissing_MarksRowInvalid(
        string code,
        string name,
        string expectedReason)
    {
        var fixture = new Fixture();
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto { SourceIndex = 1, ExternalId = "1", Code = code, Name = name }
        ], Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.CanCommit.Should().BeFalse();
        result.Value.InvalidCount.Should().Be(1);
        result.Value.Items.Single().Reason.Should().Be(expectedReason);
        fixture.SupplierRepository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(51, 10, "Supplier Code exceeds the maximum length of 50 characters.")]
    [InlineData(10, 201, "Supplier Name exceeds the maximum length of 200 characters.")]
    public async Task PreviewAsync_WhenSupplierTextExceedsDatabaseLimit_MarksRowInvalid(
        int codeLength,
        int nameLength,
        string expectedReason)
    {
        var fixture = new Fixture();
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "1",
                Code = new string('C', codeLength),
                Name = new string('N', nameLength)
            }
        ], Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.InvalidCount.Should().Be(1);
        result.Value.Items.Single().Reason.Should().Be(expectedReason);
    }

    [Fact]
    public async Task PreviewAsync_WhenExternalIdExceedsDatabaseLimit_MarksRowInvalid()
    {
        var fixture = new Fixture();
        SetupNormalizedSupplierPreview(fixture,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = new string('1', 101),
                Code = "SUP001",
                Name = "Supplier"
            }
        ], Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.InvalidCount.Should().Be(1);
        result.Value.Items.Single().Reason.Should().Be("Supplier External ID exceeds the maximum length of 100 characters.");
    }

    [Fact]
    public async Task CommitAsync_WhenPreviewContainsOnlySkipRows_DoesNotModifyMasterData()
    {
        var fixture = new Fixture();
        var run = CreatePreviewedSupplierRun(ErpMasterDataItemAction.Skip, remoteActive: false);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);

        var result = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("No importable ERP records remain in this preview.");
        fixture.SupplierRepository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.UnitOfWork.Verify(
            x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CommitAsync_WhenConflictIsUnresolved_DoesNotOpenTransaction()
    {
        var fixture = new Fixture();
        var run = CreatePreviewedSupplierRun(
            ErpMasterDataItemAction.Conflict,
            existingLocalId: 7,
            existingSource: MasterDataSource.Local);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);

        var result = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Resolve all conflicts before importing.");
        fixture.UnitOfWork.Verify(
            x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(ErpMasterDataItemAction.Reactivate, false, true)]
    [InlineData(ErpMasterDataItemAction.Deactivate, true, false)]
    public async Task CommitAsync_ForExistingErpSupplier_AppliesRemoteActiveState(
        ErpMasterDataItemAction action,
        bool localActive,
        bool remoteActive)
    {
        var fixture = new Fixture();
        var existing = Supplier.CreateErp("SUP001", "Supplier", "1", localActive, NowUtc);
        SetId(existing, 7);
        var run = CreatePreviewedSupplierRun(
            action,
            existingLocalId: 7,
            existingSource: MasterDataSource.Erp,
            remoteActive: remoteActive);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        fixture.SupplierRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([existing]);
        fixture.SupplierRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([existing]);
        fixture.SupplierRepository
            .Setup(x => x.GetByNamesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([existing]);
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var result = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        existing.IsActive.Should().Be(remoteActive);
    }

    [Fact]
    public async Task CommitAsync_WhenDatabaseTransactionFails_ReturnsFailureAndClearsTrackedChanges()
    {
        var fixture = new Fixture();
        var run = CreatePreviewedSupplierRun(ErpMasterDataItemAction.Insert);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdAsync(25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        fixture.SupplierRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Supplier>());
        fixture.SupplierRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Supplier>());
        fixture.SupplierRepository
            .Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>(async (operation, token) =>
            {
                await operation(token);
                throw new InvalidOperationException("Simulated database failure.");
            });

        var result = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Supplier,
            PreviewSyncRunId = 25
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().NotContain("Simulated database failure");
        run.Status.Should().Be(ErpMasterDataSyncStatus.Failed);
        fixture.UnitOfWork.Verify(x => x.ClearChanges(), Times.Once);
        fixture.MasterDataCache.Verify(
            x => x.RefreshSuppliersAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.ExceptionLogger.Verify(x => x.LogAsync(
            It.IsAny<Exception>(),
            It.IsAny<string>(),
            It.IsAny<string?>(),
            It.IsAny<ExceptionLogContext>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PreviewAsync_WithMoreThanOneThousandValidRows_RemainsCommitEligible()
    {
        var fixture = new Fixture();
        var records = Enumerable.Range(1, 1_100)
            .Select(index => new ErpMasterDataRecordDto
            {
                SourceIndex = index,
                ExternalId = index.ToString(),
                Code = $"S{index:0000}",
                Name = $"Supplier {index:0000}"
            })
            .ToArray();
        SetupNormalizedSupplierPreview(fixture, records, Array.Empty<Supplier>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.InsertCount.Should().Be(1_100);
        result.Value.InvalidCount.Should().Be(0);
        result.Value.CanCommit.Should().BeTrue();
        fixture.SupplierRepository.Verify(x => x.GetByNormalizedCodesAsync(
            It.Is<IReadOnlyCollection<string>>(values => values.Count == 1_100),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task MaterialPreviewAndCommit_WhenErpTypeIsNull_UsesLocalDefaultMaterialType()
    {
        var fixture = new Fixture(roleId: -1);
        var profile = CreateActiveMaterialProfile("Fallback Type", ErpInboundProtocol.OdooWebJsonRpc);
        ErpMasterDataSyncRun? persistedRun = null;
        Material? addedMaterial = null;
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = null,
                IsActive = true
            }
        ], Array.Empty<Material>());
        fixture.SyncRunRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpMasterDataSyncRun>(), It.IsAny<CancellationToken>()))
            .Callback<ErpMasterDataSyncRun, CancellationToken>((run, _) => persistedRun = run)
            .Returns(Task.CompletedTask);

        var preview = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        preview.IsSuccess.Should().BeTrue(preview.Error);
        preview.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Insert);
        preview.Value.Items.Single().MaterialType.Should().BeNull();
        preview.Value.CanCommit.Should().BeTrue();
        persistedRun.Should().NotBeNull();
        persistedRun!.Items.Single().MaterialType.Should().BeNull();
        SetId(persistedRun!, 31L);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(31, It.IsAny<CancellationToken>()))
            .ReturnsAsync(persistedRun);
        fixture.MaterialRepository
            .Setup(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()))
            .Callback<Material, CancellationToken>((material, _) => addedMaterial = material)
            .Returns(Task.CompletedTask);
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var commit = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Material,
            PreviewSyncRunId = 31
        });

        commit.IsSuccess.Should().BeTrue(commit.Error);
        addedMaterial.Should().NotBeNull();
        addedMaterial!.MaterialType.Should().Be(Material.LocalDefaultMaterialType);
        fixture.MasterDataCache.Verify(
            x => x.RefreshMaterialsAsync(CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task MaterialPreview_WhenErpTypeIsWhitespaceAndNoProfileDefault_StillInserts()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile(null, ErpInboundProtocol.OdooWebJsonRpc);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = "  ",
                IsActive = true
            }
        ], Array.Empty<Material>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Insert);
        result.Value.Items.Single().Reason.Should().NotContain("Material Type");
        result.Value.InvalidCount.Should().Be(0);
        result.Value.CanCommit.Should().BeTrue();
    }

    [Fact]
    public async Task MaterialPreview_WhenErpTypeIsProvided_KeepsItOnlyAsDiagnosticSourceData()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile("Fallback Type", ErpInboundProtocol.OdooWebJsonRpc);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = " ERP Type ",
                IsActive = true
            }
        ], Array.Empty<Material>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Insert);
        result.Value.Items.Single().MaterialType.Should().Be("ERP Type");
    }

    [Fact]
    public async Task MaterialPreview_WhenOnlyErpTypeDiffers_DoesNotProposeUpdate()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile("Fallback Type", ErpInboundProtocol.OdooWebJsonRpc);
        var existing = Material.CreateErp("11101", "Pepper - Raw", "Existing Type", "17346", true, NowUtc);
        SetId(existing, 7);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = "Different ERP Type",
                IsActive = true
            }
        ], [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Skip);
        existing.MaterialType.Should().Be("Existing Type");
    }

    [Fact]
    public async Task MaterialCommit_WhenExistingErpMaterialReceivesNullType_PreservesLocalType()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile("Fallback Type", ErpInboundProtocol.OdooWebJsonRpc);
        var existing = Material.CreateErp("11101", "Pepper", "Existing Type", "17346", true, NowUtc);
        SetId(existing, 7);
        ErpMasterDataSyncRun? persistedRun = null;
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = null,
                IsActive = true
            }
        ], [existing]);
        fixture.SyncRunRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpMasterDataSyncRun>(), It.IsAny<CancellationToken>()))
            .Callback<ErpMasterDataSyncRun, CancellationToken>((run, _) => persistedRun = run)
            .Returns(Task.CompletedTask);

        var preview = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        preview.IsSuccess.Should().BeTrue(preview.Error);
        preview.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Update);
        preview.Value.Items.Single().MaterialType.Should().BeNull();
        SetId(persistedRun!, 32L);
        fixture.SyncRunRepository
            .Setup(x => x.GetByIdWithItemsAsync(32, It.IsAny<CancellationToken>()))
            .ReturnsAsync(persistedRun);
        fixture.MaterialRepository
            .Setup(x => x.GetByNamesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Material>());
        fixture.UnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var commit = await fixture.Service.CommitAsync(new ErpMasterDataSyncRequest
        {
            MasterDataType = ErpMasterDataType.Material,
            PreviewSyncRunId = 32
        });

        commit.IsSuccess.Should().BeTrue(commit.Error);
        existing.Name.Should().Be("Pepper - Raw");
        existing.MaterialType.Should().Be("Existing Type");
    }

    [Theory]
    [InlineData(true, false, ErpMasterDataItemAction.Deactivate)]
    [InlineData(false, true, ErpMasterDataItemAction.Reactivate)]
    public async Task MaterialPreview_WhenRemoteActiveStateChanges_ProposesMatchingLifecycleAction(
        bool localActive,
        bool remoteActive,
        ErpMasterDataItemAction expectedAction)
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile(null, ErpInboundProtocol.OdooWebJsonRpc);
        var existing = Material.CreateErp("11101", "Pepper - Raw", "Existing Type", "17346", localActive, NowUtc);
        SetId(existing, 7);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = null,
                IsActive = remoteActive
            }
        ], [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(expectedAction);
    }

    [Fact]
    public async Task MaterialPreview_WhenExistingErpMaterialIsAbsent_DoesNotDeactivateIt()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile(null, ErpInboundProtocol.OdooWebJsonRpc);
        var existing = Material.CreateErp("11101", "Pepper - Raw", "Existing Type", "17346", true, NowUtc);
        SetupNormalizedMaterialPreview(fixture, profile, Array.Empty<ErpMasterDataRecordDto>(), [existing]);

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.DeactivateCount.Should().Be(0);
        result.Value.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData("", "Pepper - Raw", "Material Code is missing.")]
    [InlineData("11101", "", "Material Name is missing.")]
    public async Task MaterialPreview_WhenRequiredTextIsMissing_MarksRowInvalid(
        string code,
        string name,
        string expectedReason)
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile(null, ErpInboundProtocol.OdooWebJsonRpc);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = code,
                Name = name,
                MaterialType = null,
                IsActive = true
            }
        ], Array.Empty<Material>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Invalid);
        result.Value.Items.Single().Reason.Should().Be(expectedReason);
    }

    [Fact]
    public async Task MaterialPreview_WhenNewMaterialIsInactive_SkipsWithoutRequiringMaterialType()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile(null, ErpInboundProtocol.OdooWebJsonRpc);
        SetupNormalizedMaterialPreview(fixture, profile,
        [
            new ErpMasterDataRecordDto
            {
                SourceIndex = 1,
                ExternalId = "17346",
                Code = "11101",
                Name = "Pepper - Raw",
                MaterialType = null,
                IsActive = false
            }
        ], Array.Empty<Material>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Skip);
        result.Value.InsertCount.Should().Be(0);
    }

    [Fact]
    public async Task RestMaterialPreview_IgnoresMaterialTypeLikeOdooPreview()
    {
        var fixture = new Fixture();
        var profile = CreateActiveMaterialProfile("Fallback Type", ErpInboundProtocol.RestApi);
        fixture.ProfileRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        fixture.Client
            .Setup(x => x.FetchMaterialsAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = 1,
                EndpointUrl = "https://example.test/materials",
                Protocol = ErpInboundProtocol.RestApi,
                ResponseMappingJson = MaterialMapping,
                RawJson = """[{"id":"17346","material_code":"11101","material_name":"Pepper - Raw","active":true,"material_type":null}]"""
            }));
        fixture.MaterialRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Material>());
        fixture.MaterialRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Material>());

        var result = await fixture.Service.PreviewAsync(ErpMasterDataType.Material);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Items.Single().ProposedAction.Should().Be(ErpMasterDataItemAction.Insert);
        result.Value.Items.Single().MaterialType.Should().BeNull();
        result.Value.CanCommit.Should().BeTrue();
    }

    private const string SupplierMapping = """{"code":"supplier_code","name":"supplier_name","external_id":"id","is_active":"active"}""";
    private const string MaterialMapping = """{"code":"material_code","name":"material_name","external_id":"id","is_active":"active","material_type":"material_type"}""";

    private static ErpIntegrationProfile CreateActiveProfile()
    {
        var profile = ErpIntegrationProfile.Create("Odoo", isEnabled: true, isActive: true, createdAt: NowUtc);
        SetId(profile, 1);
        profile.ConfigureSupplierEndpoint(true, "https://example.test/suppliers", "GET", null, null, SupplierMapping);
        return profile;
    }

    private static ErpIntegrationProfile CreateActiveMaterialProfile(
        string? defaultMaterialType,
        ErpInboundProtocol protocol)
    {
        var profile = ErpIntegrationProfile.Create("Odoo", isEnabled: true, isActive: true, createdAt: NowUtc);
        SetId(profile, 1);
        profile.UpdateCore(
            "Odoo",
            true,
            true,
            "x-api-key",
            "application/json",
            OptionalFieldBehavior.Omit,
            "yyyy-MM-dd HH:mm:ss",
            defaultMaterialType);
        profile.ConfigureMaterialEndpoint(
            true,
            "https://example.test/materials",
            "GET",
            null,
            null,
            MaterialMapping);
        profile.ConfigureInboundProtocols(ErpInboundProtocol.RestApi, protocol);
        return profile;
    }

    private static void SetupNormalizedSupplierPreview(
        Fixture fixture,
        IReadOnlyList<ErpMasterDataRecordDto> records,
        IReadOnlyList<Supplier> existing)
    {
        var profile = CreateActiveProfile();
        profile.ConfigureInboundProtocols(ErpInboundProtocol.OdooWebJsonRpc, ErpInboundProtocol.RestApi);
        fixture.ProfileRepository.Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        fixture.Client.Setup(x => x.FetchSuppliersAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = 1,
                EndpointUrl = "https://example.test/web/dataset/call_kw/res.partner/search_read",
                Protocol = ErpInboundProtocol.OdooWebJsonRpc,
                NormalizedRecords = records,
                SafeRawResponsePreview = "[]",
                StatusCode = 200
            }));
        fixture.SupplierRepository.Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        fixture.SupplierRepository.Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing.Where(x => x.IsErpManaged).ToArray());
    }

    private static void SetupNormalizedMaterialPreview(
        Fixture fixture,
        ErpIntegrationProfile profile,
        IReadOnlyList<ErpMasterDataRecordDto> records,
        IReadOnlyList<Material> existing)
    {
        fixture.ProfileRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        fixture.Client
            .Setup(x => x.FetchMaterialsAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = 1,
                EndpointUrl = "https://example.test/materials",
                Protocol = profile.MaterialInboundProtocol,
                NormalizedRecords = records,
                SafeRawResponsePreview = "[]",
                StatusCode = 200
            }));
        fixture.MaterialRepository
            .Setup(x => x.GetByNormalizedCodesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        fixture.MaterialRepository
            .Setup(x => x.GetErpManagedByExternalIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing.Where(x => x.IsErpManaged).ToArray());
    }

    private static ErpMasterDataSyncRun CreatePreviewedSupplierRun(
        ErpMasterDataItemAction action,
        int? existingLocalId = null,
        MasterDataSource? existingSource = null,
        bool remoteActive = true)
    {
        var run = ErpMasterDataSyncRun.Start(
            ErpMasterDataType.Supplier,
            1,
            2,
            "admin",
            null,
            SupplierMapping,
            NowUtc);
        run.AddItem(ErpMasterDataSyncItem.Create(
            action,
            1,
            "1",
            "SUP001",
            "Supplier",
            null,
            remoteActive,
            existingLocalId,
            existingSource,
            existingLocalId.HasValue ? "Supplier" : null,
            "Test preview decision.",
            NowUtc));
        run.MarkPreviewed(
            1,
            1,
            action == ErpMasterDataItemAction.Insert ? 1 : 0,
            action == ErpMasterDataItemAction.Update ? 1 : 0,
            action == ErpMasterDataItemAction.Deactivate ? 1 : 0,
            action == ErpMasterDataItemAction.Reactivate ? 1 : 0,
            action == ErpMasterDataItemAction.Skip ? 1 : 0,
            action == ErpMasterDataItemAction.Conflict ? 1 : 0,
            action == ErpMasterDataItemAction.Invalid ? 1 : 0,
            1,
            NowUtc);
        return run;
    }

    private static void SetId<T>(T entity, object id)
    {
        typeof(T).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(entity, id);
    }

    private sealed class Fixture
    {
        public Mock<IErpMasterDataClient> Client { get; } = new();
        public Mock<IErpIntegrationProfileRepository> ProfileRepository { get; } = new();
        public Mock<IErpMasterDataSyncRunRepository> SyncRunRepository { get; } = new();
        public Mock<ISupplierRepository> SupplierRepository { get; } = new();
        public Mock<IMaterialRepository> MaterialRepository { get; } = new();
        public Mock<IAuditTrailRepository> AuditTrailRepository { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IExceptionLogger> ExceptionLogger { get; } = new();
        public Mock<IMasterDataLookupCache> MasterDataCache { get; } = new();
        public ErpMasterDataSyncService Service { get; }

        public Fixture(int roleId = 2)
        {
            var userContext = new Mock<IUserContext>();
            userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
            {
                UserId = 2,
                Username = "admin",
                RoleId = roleId,
                IsAuthenticated = true
            });

            var clock = new Mock<IDateTimeProvider>();
            clock.Setup(x => x.UtcNow).Returns(NowUtc);
            clock.Setup(x => x.Now).Returns(NowUtc.ToLocalTime());
            AuditTrailRepository
                .Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            UnitOfWork
                .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            SupplierRepository
                .Setup(x => x.GetByNamesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<Supplier>());
            MaterialRepository
                .Setup(x => x.GetByNamesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<Material>());
            ExceptionLogger
                .Setup(x => x.LogAsync(
                    It.IsAny<Exception>(),
                    It.IsAny<string>(),
                    It.IsAny<string?>(),
                    It.IsAny<ExceptionLogContext>(),
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Service = new ErpMasterDataSyncService(
                Client.Object,
                ProfileRepository.Object,
                SyncRunRepository.Object,
                SupplierRepository.Object,
                MaterialRepository.Object,
                AuditTrailRepository.Object,
                UnitOfWork.Object,
                userContext.Object,
                clock.Object,
                new ErpInboundPreviewParser(),
                ExceptionLogger.Object,
                MasterDataCache.Object);
        }
    }
}
