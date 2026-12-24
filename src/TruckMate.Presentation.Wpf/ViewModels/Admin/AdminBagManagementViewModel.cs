using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Bags.Services;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Shared;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminBagManagementViewModel : BagManagementViewModel
{
    public AdminBagManagementViewModel(
        IBagManagementService bagService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
        : base(bagService, dialogService, exceptionLogger, showAuditColumns: false)
    {
    }
}
