using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Settings;

public sealed class CompanyProfileEditTests
{
    private static CompanyProfile StoredProfile() => new(
        "Eco Spices (Pvt) Ltd", "12 Galle Road, Colombo", "+94 11 000 0000",
        @"C:\ProgramData\TruckMate_ECOSpices\logo.png", "Weighbridge ticket", "Thank you");

    [Fact]
    public async Task ExistingProfile_Loads_WithEveryEditableField()
    {
        var service = CreateService(StoredProfile(), out _);

        var dto = await service.GetAsync(CancellationToken.None);

        dto.Should().NotBeNull();
        dto!.Name.Should().Be("Eco Spices (Pvt) Ltd");
        dto.Address.Should().Be("12 Galle Road, Colombo");
        dto.Contact.Should().Be("+94 11 000 0000");
        dto.LogoPath.Should().Be(@"C:\ProgramData\TruckMate_ECOSpices\logo.png");
        dto.HeaderText.Should().Be("Weighbridge ticket");
        dto.FooterText.Should().Be("Thank you");
    }

    [Fact]
    public async Task SaveWithoutEdits_PreservesAllFields()
    {
        var stored = StoredProfile();
        var service = CreateService(stored, out var unitOfWork);
        var loaded = (await service.GetAsync(CancellationToken.None))!;

        var save = CompanyProfileEditState.BuildSaveDto(
            loaded.Id, loaded.Name, loaded.Address, loaded.Contact, loaded.HeaderText, loaded.FooterText, loaded.LogoPath);
        var result = await service.SaveAsync(save, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        stored.Name.Should().Be("Eco Spices (Pvt) Ltd");
        stored.Address.Should().Be("12 Galle Road, Colombo");
        stored.Contact.Should().Be("+94 11 000 0000");
        stored.LogoPath.Should().Be(@"C:\ProgramData\TruckMate_ECOSpices\logo.png");
        stored.HeaderText.Should().Be("Weighbridge ticket");
        stored.FooterText.Should().Be("Thank you");
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EditingOneField_DoesNotBlankTheOthers()
    {
        var stored = StoredProfile();
        var service = CreateService(stored, out _);
        var loaded = (await service.GetAsync(CancellationToken.None))!;

        var save = CompanyProfileEditState.BuildSaveDto(
            loaded.Id, "  Eco Spices Exports  ", loaded.Address, loaded.Contact, loaded.HeaderText, loaded.FooterText, loaded.LogoPath);
        await service.SaveAsync(save, CancellationToken.None);

        stored.Name.Should().Be("Eco Spices Exports");
        stored.Address.Should().Be("12 Galle Road, Colombo");
        stored.Contact.Should().Be("+94 11 000 0000");
        stored.LogoPath.Should().Be(@"C:\ProgramData\TruckMate_ECOSpices\logo.png");
        stored.HeaderText.Should().Be("Weighbridge ticket");
        stored.FooterText.Should().Be("Thank you");
    }

    [Fact]
    public void BuildSaveDto_TrimsText_AndTurnsEmptyOptionalValuesIntoNull()
    {
        var dto = CompanyProfileEditState.BuildSaveDto(5, " N ", " A ", null, "  ", "", " ");

        dto.Id.Should().Be(5);
        dto.Name.Should().Be("N");
        dto.Address.Should().Be("A");
        dto.Contact.Should().BeEmpty();
        dto.HeaderText.Should().BeNull();
        dto.FooterText.Should().BeNull();
        dto.LogoPath.Should().BeNull();
    }

    [Fact]
    public void Save_IsDisabledUntilTheProfileHasLoaded()
    {
        var state = new CompanyProfileEditState();

        state.CanSave.Should().BeFalse("a never-loaded form still holds blank defaults");

        state.BeginLoad();
        state.CanSave.Should().BeFalse();
        state.StatusMessage.Should().Be(CompanyProfileEditState.LoadingMessage);

        state.CompleteLoad();
        state.CanSave.Should().BeTrue();
        state.StatusMessage.Should().BeEmpty();
    }

    [Fact]
    public void LoadFailure_PreventsSave_UntilALaterLoadSucceeds()
    {
        var state = new CompanyProfileEditState();
        state.BeginLoad();
        state.CompleteLoad();

        state.BeginLoad();
        state.FailLoad();

        state.CanSave.Should().BeFalse();
        state.StatusMessage.Should().Be(CompanyProfileEditState.LoadFailedMessage);

        state.BeginLoad();
        state.CompleteLoad();
        state.CanSave.Should().BeTrue();
    }

    private static CompanyProfileService CreateService(CompanyProfile stored, out Mock<IUnitOfWork> unitOfWork)
    {
        var repository = new Mock<ICompanyProfileRepository>();
        repository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(stored);

        unitOfWork = new Mock<IUnitOfWork>();
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = -1,
            Username = "MASTERADMIN",
            RoleId = -1
        });

        return new CompanyProfileService(repository.Object, unitOfWork.Object, userContext.Object);
    }
}
