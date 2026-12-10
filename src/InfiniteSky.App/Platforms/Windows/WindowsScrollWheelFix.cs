#if WINDOWS
using Microsoft.Maui.Controls.Handlers.Items;
using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility;
using WinScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode;
using WinSolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;

namespace InfiniteSky.App.Platforms.Windows;

/// <summary>
/// Fixes WinUI 3 / .NET MAUI mouse-wheel scrolling across all ScrollView and CollectionView
/// instances (including when hovering over cards with shadows, transparent gaps, or nested items).
/// </summary>
public static class WindowsScrollWheelFix
{
    private const double WheelScrollPixelsPerNotch = 96.0;

    public static void Apply()
    {
        ScrollViewHandler.Mapper.AppendToMapping("WindowsMouseWheelFix", (handler, _) =>
        {
            if (handler.PlatformView is ScrollViewer sv)
            {
                ConfigureScrollViewer(sv);
            }
        });

        CollectionViewHandler.Mapper.AppendToMapping("WindowsMouseWheelFix", (handler, _) =>
        {
            if (handler.PlatformView is ListViewBase listView)
            {
                ScrollViewer.SetVerticalScrollMode(listView, WinScrollMode.Enabled);
                ScrollViewer.SetVerticalScrollBarVisibility(listView, WinScrollBarVisibility.Auto);
                ScrollViewer.SetIsVerticalRailEnabled(listView, true);

                void OnLoaded(object sender, RoutedEventArgs args)
                {
                    listView.Loaded -= OnLoaded;
                    var innerSv = FindDescendantScrollViewer(listView);
                    if (innerSv != null)
                    {
                        ConfigureScrollViewer(innerSv);
                    }
                }

                if (listView.IsLoaded)
                {
                    var innerSv = FindDescendantScrollViewer(listView);
                    if (innerSv != null)
                        ConfigureScrollViewer(innerSv);
                }
                else
                {
                    listView.Loaded += OnLoaded;
                }
            }
        });
    }

    private static void ConfigureScrollViewer(ScrollViewer sv)
    {
        if (sv.Background == null)
        {
            sv.Background = new WinSolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        if (sv.VerticalScrollMode == WinScrollMode.Disabled)
        {
            sv.VerticalScrollMode = WinScrollMode.Enabled;
        }
        sv.VerticalScrollBarVisibility = WinScrollBarVisibility.Auto;
        sv.IsVerticalRailEnabled = true;

        if (Equals(sv.Tag, "WheelFixAttached"))
            return;
        sv.Tag = "WheelFixAttached";

        sv.AddHandler(
            UIElement.PointerWheelChangedEvent,
            new PointerEventHandler((sender, e) =>
            {
                if (sender is not ScrollViewer viewer || viewer.ScrollableHeight <= 0)
                    return;

                var point = e.GetCurrentPoint(viewer);
                if (point.Properties.IsHorizontalMouseWheel)
                    return;

                int wheelDelta = point.Properties.MouseWheelDelta;
                if (wheelDelta == 0)
                    return;

                double scrollDelta = -(wheelDelta / 120.0) * WheelScrollPixelsPerNotch;
                double targetOffset = Math.Clamp(viewer.VerticalOffset + scrollDelta, 0, viewer.ScrollableHeight);

                if (Math.Abs(targetOffset - viewer.VerticalOffset) > 0.5)
                {
                    viewer.ChangeView(null, targetOffset, null, disableAnimation: false);
                    e.Handled = true;
                }
            }),
            handledEventsToo: false);
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv)
                return sv;

            var nested = FindDescendantScrollViewer(child);
            if (nested != null)
                return nested;
        }
        return null;
    }
}
#endif
