using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Bags.Services;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Shared;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminBagManagementViewModel : BagManagementViewModel
{
    public SuperAdminBagManagementViewModel(
        IBagManagementService bagService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
        : base(bagService, dialogService, exceptionLogger, showAuditColumns: true)
    {
    }
}
