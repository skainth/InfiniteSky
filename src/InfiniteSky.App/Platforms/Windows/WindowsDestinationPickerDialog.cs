using InfiniteSky.Core.Interfaces;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinUiApp = Microsoft.UI.Xaml.Application;
using WinUiColor = Windows.UI.Color;
using WinUiThickness = Microsoft.UI.Xaml.Thickness;
using WinUiCornerRadius = Microsoft.UI.Xaml.CornerRadius;
using WinUiHorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment;
using WinUiVerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment;
using WinUiGrid = Microsoft.UI.Xaml.Controls.Grid;
using WinUiBorder = Microsoft.UI.Xaml.Controls.Border;
using WinUiOrientation = Microsoft.UI.Xaml.Controls.Orientation;
using ColumnDefinition = Microsoft.UI.Xaml.Controls.ColumnDefinition;
using RowDefinition = Microsoft.UI.Xaml.Controls.RowDefinition;
using GridLength = Microsoft.UI.Xaml.GridLength;
using GridUnitType = Microsoft.UI.Xaml.GridUnitType;
using FontWeights = Microsoft.UI.Text.FontWeights;
using ListViewSelectionMode = Microsoft.UI.Xaml.Controls.ListViewSelectionMode;
using SolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;

namespace InfiniteSky.App.Platforms.Windows;

internal static class WindowsDestinationPickerDialog
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    private sealed class WinDestinationGroup : List<DestinationPickerItem>
    {
        public string DisplayHeader { get; }
        public int FolderCount => Count;

        public WinDestinationGroup(string displayHeader, IEnumerable<DestinationPickerItem> items)
            : base(items)
        {
            DisplayHeader = displayHeader;
        }

        public override string ToString() => $"{DisplayHeader} ({Count})";
    }

    private sealed class RowVisualRefs
    {
        public required DestinationPickerItem Item { get; set; }
        public required WinUiBorder RootBorder { get; init; }
        public required Rectangle SelectionPill { get; init; }
        public required FontIcon GlyphIcon { get; init; }
        public required TextBlock LabelText { get; init; }
        public bool IsHovered { get; set; }
    }

    public static async Task<DestinationPickerResult?> ShowAsync(DestinationPickerRequest request, CancellationToken ct = default)
    {
        if (!await DialogGate.WaitAsync(0, ct).ConfigureAwait(false))
            return new DestinationPickerResult { Cancelled = true };

        try
        {
            return await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var winUiWindow = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
                var xamlRoot = winUiWindow?.Content?.XamlRoot;
                if (xamlRoot == null)
                    return null;

                var isDark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
                var elementTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
                var brushes = ThemeBrushes.Resolve(isDark);

                var selectedId = string.IsNullOrWhiteSpace(request.SelectedId)
                    ? DestinationPickerRequest.InPlaceId
                    : request.SelectedId;
                var acceptedViaDoubleTap = false;

                // Title header with counts
                var titleGrid = new WinUiGrid
                {
                    ColumnSpacing = 12
                };
                titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleBlock = new TextBlock
                {
                    Text = request.Title,
                    FontSize = 18,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = WinUiVerticalAlignment.Center
                };
                titleGrid.Children.Add(titleBlock);

                var rootLabel = request.Groups.Count == 1 ? "root" : "roots";
                var folderLabel = request.TotalFolderCount == 1 ? "folder" : "folders";
                var countBlock = new TextBlock
                {
                    Text = $"{request.Groups.Count} {rootLabel} · {request.TotalFolderCount} {folderLabel}",
                    FontSize = 12,
                    Foreground = brushes.TextSecondary,
                    VerticalAlignment = WinUiVerticalAlignment.Center
                };
                WinUiGrid.SetColumn(countBlock, 1);
                titleGrid.Children.Add(countBlock);

                // Root dialog content
                var contentRoot = new WinUiGrid
                {
                    MinWidth = 440,
                    MaxWidth = 520,
                    RowSpacing = 0
                };
                contentRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Pinned In-place
                contentRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Divider
                contentRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Grouped list

                var dialog = new ContentDialog
                {
                    XamlRoot = xamlRoot,
                    RequestedTheme = elementTheme,
                    Title = titleGrid,
                    Content = contentRoot,
                    PrimaryButtonText = "Use Folder",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary
                };

                var rowRefsById = new Dictionary<string, RowVisualRefs>(StringComparer.OrdinalIgnoreCase);

                void UpdateRowAppearance(RowVisualRefs refs)
                {
                    var isSelected = string.Equals(selectedId, refs.Item.Id, StringComparison.OrdinalIgnoreCase);
                    refs.SelectionPill.Visibility = isSelected ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
                    refs.LabelText.FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal;

                    if (isSelected)
                    {
                        refs.RootBorder.Background = brushes.RowSelected;
                    }
                    else if (!refs.Item.CanWrite)
                    {
                        refs.RootBorder.Background = refs.Item.IndexInGroup % 2 == 1 ? brushes.AltRow : brushes.Transparent;
                    }
                    else if (refs.IsHovered)
                    {
                        refs.RootBorder.Background = brushes.RowHover;
                    }
                    else
                    {
                        refs.RootBorder.Background = refs.Item.IndexInGroup % 2 == 1 ? brushes.AltRow : brushes.Transparent;
                    }

                    if (refs.Item.IsInPlace)
                    {
                        refs.GlyphIcon.Foreground = isSelected ? brushes.AccentText : brushes.TextSecondary;
                    }
                    else if (!refs.Item.CanWrite)
                    {
                        refs.GlyphIcon.Foreground = brushes.TextDisabled;
                    }
                    else if (refs.Item.IsSuggested)
                    {
                        refs.GlyphIcon.Foreground = brushes.AccentText;
                    }
                    else
                    {
                        refs.GlyphIcon.Foreground = isSelected ? brushes.AccentText : brushes.TextSecondary;
                    }
                }

                void RefreshAllRows()
                {
                    foreach (var refs in rowRefsById.Values)
                    {
                        UpdateRowAppearance(refs);
                    }
                }

                // Build pinned In-place row
                var inPlaceRefs = BuildRowVisual(request.InPlaceItem, brushes, compact: true);
                rowRefsById[request.InPlaceItem.Id] = inPlaceRefs;
                UpdateRowAppearance(inPlaceRefs);

                inPlaceRefs.RootBorder.Margin = new WinUiThickness(0, 2, 0, 6);
                inPlaceRefs.RootBorder.PointerEntered += (_, _) =>
                {
                    inPlaceRefs.IsHovered = true;
                    UpdateRowAppearance(inPlaceRefs);
                };
                inPlaceRefs.RootBorder.PointerExited += (_, _) =>
                {
                    inPlaceRefs.IsHovered = false;
                    UpdateRowAppearance(inPlaceRefs);
                };

                Microsoft.UI.Xaml.Controls.ListView? listView = null;

                inPlaceRefs.RootBorder.Tapped += (_, _) =>
                {
                    selectedId = DestinationPickerRequest.InPlaceId;
                    if (listView != null)
                        listView.SelectedItem = null;
                    RefreshAllRows();
                };
                inPlaceRefs.RootBorder.DoubleTapped += (_, _) =>
                {
                    selectedId = DestinationPickerRequest.InPlaceId;
                    acceptedViaDoubleTap = true;
                    dialog.Hide();
                };

                contentRoot.Children.Add(inPlaceRefs.RootBorder);

                // Divider beneath pinned In-place
                var divider = new Rectangle
                {
                    Height = 1,
                    Fill = brushes.Divider,
                    HorizontalAlignment = WinUiHorizontalAlignment.Stretch,
                    Margin = new WinUiThickness(0, 0, 0, 4)
                };
                WinUiGrid.SetRow(divider, 1);
                contentRoot.Children.Add(divider);

                if (request.Groups.Count == 0)
                {
                    var emptyText = new TextBlock
                    {
                        Text = "No destination folders configured in Settings.",
                        FontSize = 12,
                        Foreground = brushes.TextSecondary,
                        Margin = new WinUiThickness(12, 16, 12, 16),
                        TextWrapping = TextWrapping.Wrap
                    };
                    WinUiGrid.SetRow(emptyText, 2);
                    contentRoot.Children.Add(emptyText);
                }
                else
                {
                    var winGroups = request.Groups
                        .Select(g => new WinDestinationGroup(g.DisplayHeader, g.Items))
                        .ToList();

                    var cvs = new CollectionViewSource
                    {
                        IsSourceGrouped = true,
                        Source = winGroups
                    };

                    var headerBgHex = isDark ? "#252525" : "#F8F8F8";
                    var headerFgHex = isDark ? "#C5C5C5" : "#5D5D5D";
                    var headerBorderHex = isDark ? "#17FFFFFF" : "#14000000";

                    var groupHeaderTemplate = (Microsoft.UI.Xaml.DataTemplate)XamlReader.Load(
                        $@"<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                            <Border Background=""{headerBgHex}""
                                    BorderBrush=""{headerBorderHex}""
                                    BorderThickness=""0,0,0,1""
                                    Padding=""12,6,12,6""
                                    Margin=""0,6,0,2"">
                                <TextBlock Text=""{{Binding}}""
                                           FontSize=""12""
                                           FontWeight=""SemiBold""
                                           Foreground=""{headerFgHex}""
                                           TextTrimming=""CharacterEllipsis"" />
                            </Border>
                        </DataTemplate>");

                    var headerTemplate = (Microsoft.UI.Xaml.Controls.ControlTemplate)XamlReader.Load(
                        @"<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" TargetType=""ListViewHeaderItem"">
                            <ContentPresenter Content=""{TemplateBinding Content}""
                                              ContentTemplate=""{TemplateBinding ContentTemplate}""
                                              HorizontalAlignment=""Stretch""
                                              VerticalAlignment=""Stretch"" />
                        </ControlTemplate>");

                    var headerContainerStyle = new Microsoft.UI.Xaml.Style(typeof(ListViewHeaderItem));
                    headerContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.TemplateProperty, headerTemplate));
                    headerContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.HorizontalContentAlignmentProperty, WinUiHorizontalAlignment.Stretch));
                    headerContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MarginProperty, new WinUiThickness(0)));
                    headerContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.PaddingProperty, new WinUiThickness(0)));
                    headerContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MinHeightProperty, 0d));

                    var itemTemplate = (Microsoft.UI.Xaml.DataTemplate)XamlReader.Load(
                        @"<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                            <Grid HorizontalAlignment=""Stretch"" />
                        </DataTemplate>");

                    var itemContainerStyle = new Microsoft.UI.Xaml.Style(typeof(ListViewItem));
                    itemContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.HorizontalContentAlignmentProperty, WinUiHorizontalAlignment.Stretch));
                    itemContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MarginProperty, new WinUiThickness(0, 1, 0, 1)));
                    itemContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.PaddingProperty, new WinUiThickness(0)));
                    itemContainerStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MinHeightProperty, 0d));

                    var itemsPanelTemplate = (ItemsPanelTemplate)XamlReader.Load(
                        @"<ItemsPanelTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                            <ItemsStackPanel AreStickyGroupHeadersEnabled=""True"" />
                        </ItemsPanelTemplate>");

                    listView = new Microsoft.UI.Xaml.Controls.ListView
                    {
                        ItemsSource = cvs.View,
                        ItemTemplate = itemTemplate,
                        SelectionMode = ListViewSelectionMode.Single,
                        IsItemClickEnabled = false,
                        ShowsScrollingPlaceholders = false,
                        MaxHeight = 380,
                        ItemsPanel = itemsPanelTemplate,
                        ItemContainerStyle = itemContainerStyle
                    };

                    listView.GroupStyle.Add(new GroupStyle
                    {
                        HeaderTemplate = groupHeaderTemplate,
                        HeaderContainerStyle = headerContainerStyle,
                        HidesIfEmpty = true
                    });

                    listView.ContainerContentChanging += (_, args) =>
                    {
                        args.Handled = true;

                        if (args.InRecycleQueue)
                        {
                            if (args.ItemContainer.ContentTemplateRoot is WinUiGrid recycledHost)
                            {
                                recycledHost.Children.Clear();
                            }
                            if (args.ItemContainer.Tag is RowVisualRefs oldRefs)
                            {
                                rowRefsById.Remove(oldRefs.Item.Id);
                                args.ItemContainer.Tag = null;
                            }
                            return;
                        }

                        if (args.Item is not DestinationPickerItem item ||
                            args.ItemContainer.ContentTemplateRoot is not WinUiGrid host)
                        {
                            return;
                        }

                        args.ItemContainer.IsEnabled = item.CanWrite;

                        // Clear stale tracking if this container is reused for a different item
                        if (args.ItemContainer.Tag is RowVisualRefs previousRefs)
                        {
                            rowRefsById.Remove(previousRefs.Item.Id);
                        }

                        var refs = BuildRowVisual(item, brushes, compact: true);
                        host.Children.Clear();
                        host.Children.Add(refs.RootBorder);
                        args.ItemContainer.Tag = refs;
                        rowRefsById[item.Id] = refs;
                        UpdateRowAppearance(refs);

                        refs.RootBorder.PointerEntered += (_, _) =>
                        {
                            if (!refs.Item.CanWrite) return;
                            refs.IsHovered = true;
                            UpdateRowAppearance(refs);
                        };
                        refs.RootBorder.PointerExited += (_, _) =>
                        {
                            refs.IsHovered = false;
                            UpdateRowAppearance(refs);
                        };
                        refs.RootBorder.DoubleTapped += (_, _) =>
                        {
                            if (!refs.Item.CanWrite) return;
                            selectedId = refs.Item.Id;
                            acceptedViaDoubleTap = true;
                            dialog.Hide();
                        };
                    };

                    listView.SelectionChanged += (_, _) =>
                    {
                        if (listView.SelectedItem is DestinationPickerItem item)
                        {
                            if (!item.CanWrite)
                            {
                                listView.SelectedItem = null;
                                return;
                            }
                            selectedId = item.Id;
                            RefreshAllRows();
                        }
                    };

                    // Pre-select configured item if applicable
                    if (!string.Equals(selectedId, DestinationPickerRequest.InPlaceId, StringComparison.Ordinal))
                    {
                        var initialMatch = winGroups
                            .SelectMany(g => g)
                            .FirstOrDefault(i => i.CanWrite && string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase));
                        if (initialMatch != null)
                        {
                            listView.SelectedItem = initialMatch;
                            listView.ScrollIntoView(initialMatch);
                        }
                    }

                    WinUiGrid.SetRow(listView, 2);
                    contentRoot.Children.Add(listView);
                }

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary && !acceptedViaDoubleTap)
                {
                    return new DestinationPickerResult { Cancelled = true };
                }

                if (string.Equals(selectedId, DestinationPickerRequest.InPlaceId, StringComparison.Ordinal))
                {
                    return new DestinationPickerResult
                    {
                        Cancelled = false,
                        IsInPlace = true
                    };
                }

                return new DestinationPickerResult
                {
                    Cancelled = false,
                    IsInPlace = false,
                    SelectedDestinationId = selectedId
                };
            });
        }
        finally
        {
            DialogGate.Release();
        }
    }

    private static RowVisualRefs BuildRowVisual(DestinationPickerItem item, ThemeBrushes brushes, bool compact)
    {
        var grid = new WinUiGrid
        {
            ColumnSpacing = 10,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var glyph = !item.CanWrite
            ? "\uE72E" // Lock
            : (item.IsInPlace
                ? "\uE8B7" // Folder
                : (item.IsSuggested ? "\uE734" : "\uE8B7")); // Outline star / Folder

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 15,
            VerticalAlignment = WinUiVerticalAlignment.Center,
            HorizontalAlignment = WinUiHorizontalAlignment.Center
        };
        grid.Children.Add(icon);

        var textStack = new StackPanel
        {
            Orientation = WinUiOrientation.Vertical,
            Spacing = 1,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };

        var labelRow = new StackPanel
        {
            Orientation = WinUiOrientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };

        var labelText = new TextBlock
        {
            Text = item.Label,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = item.CanWrite ? brushes.TextPrimary : brushes.TextDisabled
        };
        labelRow.Children.Add(labelText);

        if (item.IsSuggested)
        {
            var suggestedBadge = new WinUiBorder
            {
                Background = brushes.BadgeBg,
                CornerRadius = new WinUiCornerRadius(4),
                Padding = new WinUiThickness(6, 1, 6, 1),
                VerticalAlignment = WinUiVerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "Suggested",
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = brushes.AccentText
                }
            };
            labelRow.Children.Add(suggestedBadge);
        }

        if (!item.CanWrite)
        {
            var readOnlyBadge = new WinUiBorder
            {
                BorderBrush = brushes.BorderStrong,
                BorderThickness = new WinUiThickness(1),
                CornerRadius = new WinUiCornerRadius(4),
                Padding = new WinUiThickness(5, 1, 5, 1),
                VerticalAlignment = WinUiVerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "Read-only",
                    FontSize = 11,
                    Foreground = brushes.TextSecondary
                }
            };
            labelRow.Children.Add(readOnlyBadge);
        }

        textStack.Children.Add(labelRow);

        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            var subtitleText = new TextBlock
            {
                Text = item.Subtitle,
                FontSize = 11.5,
                Foreground = item.CanWrite ? brushes.TextSecondary : brushes.TextDisabled,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            textStack.Children.Add(subtitleText);
        }

        WinUiGrid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        // Container holding the 3px Fluent left accent selection pill + content
        var outerGrid = new WinUiGrid();
        outerGrid.Children.Add(grid);

        var pill = new Rectangle
        {
            Width = 3,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Fill = brushes.AccentFill,
            HorizontalAlignment = WinUiHorizontalAlignment.Left,
            VerticalAlignment = WinUiVerticalAlignment.Stretch,
            Margin = new WinUiThickness(-8, 4, 0, 4),
            Visibility = Microsoft.UI.Xaml.Visibility.Collapsed
        };
        outerGrid.Children.Add(pill);

        var rootBorder = new WinUiBorder
        {
            CornerRadius = new WinUiCornerRadius(4),
            Padding = compact ? new WinUiThickness(12, 7, 12, 7) : new WinUiThickness(12, 9, 12, 9),
            Opacity = item.CanWrite ? 1.0 : 0.62,
            Child = outerGrid
        };

        if (!string.IsNullOrWhiteSpace(item.FullPath))
        {
            ToolTipService.SetToolTip(rootBorder, item.FullPath);
        }

        return new RowVisualRefs
        {
            Item = item,
            RootBorder = rootBorder,
            SelectionPill = pill,
            GlyphIcon = icon,
            LabelText = labelText
        };
    }

    private sealed class ThemeBrushes
    {
        public required Microsoft.UI.Xaml.Media.Brush Transparent { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AltRow { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush RowHover { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush RowSelected { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AccentFill { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AccentText { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush BadgeBg { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush TextPrimary { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush TextSecondary { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush TextDisabled { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush Divider { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush BorderStrong { get; init; }

        public static ThemeBrushes Resolve(bool isDark)
        {
            var themeKey = isDark ? "Dark" : "Light";
            var dict = FindThemeDictionary(themeKey);

            Microsoft.UI.Xaml.Media.Brush Lookup(string key, WinUiColor fallback)
            {
                if (dict != null && dict.TryGetValue(key, out var val) && val is Microsoft.UI.Xaml.Media.Brush b)
                    return b;
                return new SolidColorBrush(fallback);
            }

            if (isDark)
            {
                return new ThemeBrushes
                {
                    Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    AltRow = Lookup("SubtleFillColorSecondaryBrush", WinUiColor.FromArgb(0x0B, 0xFF, 0xFF, 0xFF)),
                    RowHover = Lookup("SubtleFillColorTertiaryBrush", WinUiColor.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                    RowSelected = Lookup("ControlFillColorSecondaryBrush", WinUiColor.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                    AccentFill = Lookup("AccentFillColorDefaultBrush", WinUiColor.FromArgb(0xFF, 0x60, 0xCD, 0xFF)),
                    AccentText = Lookup("AccentTextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0x7C, 0xE0, 0xFF)),
                    BadgeBg = Lookup("SystemFillColorAttentionBackgroundBrush", WinUiColor.FromArgb(0x28, 0x60, 0xCD, 0xFF)),
                    TextPrimary = Lookup("TextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)),
                    TextSecondary = Lookup("TextFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0xC5, 0xC5, 0xC5)),
                    TextDisabled = Lookup("TextFillColorDisabledBrush", WinUiColor.FromArgb(0xFF, 0x7A, 0x7A, 0x7A)),
                    Divider = Lookup("DividerStrokeColorDefaultBrush", WinUiColor.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                    BorderStrong = Lookup("ControlStrokeColorSecondaryBrush", WinUiColor.FromArgb(0x28, 0xFF, 0xFF, 0xFF))
                };
            }

            return new ThemeBrushes
            {
                Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                AltRow = Lookup("SubtleFillColorSecondaryBrush", WinUiColor.FromArgb(0x0A, 0x00, 0x00, 0x00)),
                RowHover = Lookup("SubtleFillColorTertiaryBrush", WinUiColor.FromArgb(0x0E, 0x00, 0x00, 0x00)),
                RowSelected = Lookup("ControlFillColorSecondaryBrush", WinUiColor.FromArgb(0x13, 0x00, 0x00, 0x00)),
                AccentFill = Lookup("AccentFillColorDefaultBrush", WinUiColor.FromArgb(0xFF, 0x00, 0x67, 0xC0)),
                AccentText = Lookup("AccentTextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0x00, 0x5A, 0x9E)),
                BadgeBg = Lookup("SystemFillColorAttentionBackgroundBrush", WinUiColor.FromArgb(0x1A, 0x00, 0x67, 0xC0)),
                TextPrimary = Lookup("TextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0x1B, 0x1B, 0x1B)),
                TextSecondary = Lookup("TextFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0x5D, 0x5D, 0x5D)),
                TextDisabled = Lookup("TextFillColorDisabledBrush", WinUiColor.FromArgb(0xFF, 0x9B, 0x9B, 0x9B)),
                Divider = Lookup("DividerStrokeColorDefaultBrush", WinUiColor.FromArgb(0x16, 0x00, 0x00, 0x00)),
                BorderStrong = Lookup("ControlStrokeColorSecondaryBrush", WinUiColor.FromArgb(0x24, 0x00, 0x00, 0x00))
            };
        }

        private static Microsoft.UI.Xaml.ResourceDictionary? FindThemeDictionary(string themeKey)
        {
            var resources = WinUiApp.Current?.Resources;
            if (resources == null)
                return null;

            if (resources.ThemeDictionaries.TryGetValue(themeKey, out var obj) && obj is Microsoft.UI.Xaml.ResourceDictionary rd)
                return rd;

            foreach (var merged in resources.MergedDictionaries)
            {
                if (merged.ThemeDictionaries.TryGetValue(themeKey, out var mObj) && mObj is Microsoft.UI.Xaml.ResourceDictionary mrd)
                    return mrd;
            }

            return null;
        }
    }
}
