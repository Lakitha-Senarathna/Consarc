using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorMenuItemViewModel : ViewModelBase
{
    private string _title = string.Empty;
    private string _iconPath = string.Empty;
    private double _left;
    private double _top;
    private double _diameter = 96;
    private double _iconSize = 34;
    private double _opacity = 1.0;
    private int _zIndex;
    private bool _isSelected;

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string IconPath
    {
        get => _iconPath;
        set => SetProperty(ref _iconPath, value);
    }

    public double Left
    {
        get => _left;
        set => SetProperty(ref _left, value);
    }

    public double Top
    {
        get => _top;
        set => SetProperty(ref _top, value);
    }

    public double Diameter
    {
        get => _diameter;
        set => SetProperty(ref _diameter, value);
    }

    public double IconSize
    {
        get => _iconSize;
        set => SetProperty(ref _iconSize, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => SetProperty(ref _opacity, value);
    }

    public int ZIndex
    {
        get => _zIndex;
        set => SetProperty(ref _zIndex, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}



//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

//public sealed class OperatorMenuItemViewModel : ViewModelBase
//{
//    private string _title = string.Empty;
//    private string _iconPath = string.Empty;
//    private double _left;
//    private double _top;
//    private double _diameter = 96;
//    private double _iconSize = 34;
//    private double _opacity = 1.0;
//    private int _zIndex;
//    private bool _isSelected;

//    public string Title
//    {
//        get => _title;
//        set => SetProperty(ref _title, value);
//    }

//    public string IconPath
//    {
//        get => _iconPath;
//        set => SetProperty(ref _iconPath, value);
//    }

//    public double Left
//    {
//        get => _left;
//        set => SetProperty(ref _left, value);
//    }

//    public double Top
//    {
//        get => _top;
//        set => SetProperty(ref _top, value);
//    }

//    public double Diameter
//    {
//        get => _diameter;
//        set => SetProperty(ref _diameter, value);
//    }

//    public double IconSize
//    {
//        get => _iconSize;
//        set => SetProperty(ref _iconSize, value);
//    }

//    public double Opacity
//    {
//        get => _opacity;
//        set => SetProperty(ref _opacity, value);
//    }

//    public int ZIndex
//    {
//        get => _zIndex;
//        set => SetProperty(ref _zIndex, value);
//    }

//    public bool IsSelected
//    {
//        get => _isSelected;
//        set => SetProperty(ref _isSelected, value);
//    }
//}



//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

//public sealed class OperatorMenuItemViewModel : ViewModelBase
//{
//    private string _title = string.Empty;
//    private string _iconPath = string.Empty;
//    private double _offsetX;
//    private double _offsetY;
//    private double _scale = 1.0;
//    private double _opacity = 1.0;
//    private int _zIndex;
//    private bool _isSelected;

//    public string Title
//    {
//        get => _title;
//        set => SetProperty(ref _title, value);
//    }

//    public string IconPath
//    {
//        get => _iconPath;
//        set => SetProperty(ref _iconPath, value);
//    }

//    public double OffsetX
//    {
//        get => _offsetX;
//        set => SetProperty(ref _offsetX, value);
//    }

//    public double OffsetY
//    {
//        get => _offsetY;
//        set => SetProperty(ref _offsetY, value);
//    }

//    public double Scale
//    {
//        get => _scale;
//        set => SetProperty(ref _scale, value);
//    }

//    public double Opacity
//    {
//        get => _opacity;
//        set => SetProperty(ref _opacity, value);
//    }

//    public int ZIndex
//    {
//        get => _zIndex;
//        set => SetProperty(ref _zIndex, value);
//    }

//    public bool IsSelected
//    {
//        get => _isSelected;
//        set => SetProperty(ref _isSelected, value);
//    }
//}