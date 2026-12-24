using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Settings;

public sealed class ServiceToggleDto
{
    public int Id { get; set; }
    public FeatureToggleType Feature { get; set; }
    public bool IsEnabled { get; set; }
}



//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.DTOs.Settings;

//public sealed class ServiceToggleDto
//{
//    public int Id { get; init; }
//    public FeatureToggleType Feature { get; init; }
//    public bool IsEnabled { get; init; }
//}