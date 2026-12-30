using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Services.Scanner;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WinUiApp = Microsoft.UI.Xaml.Application;
using WinUiBorder = Microsoft.UI.Xaml.Controls.Border;
using WinUiButton = Microsoft.UI.Xaml.Controls.Button;
using WinUiColor = Windows.UI.Color;
using WinUiCornerRadius = Microsoft.UI.Xaml.CornerRadius;
using WinUiGrid = Microsoft.UI.Xaml.Controls.Grid;
using WinUiHorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment;
using WinUiListView = Microsoft.UI.Xaml.Controls.ListView;
using WinUiOrientation = Microsoft.UI.Xaml.Controls.Orientation;
using WinUiThickness = Microsoft.UI.Xaml.Thickness;
using WinUiVerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment;
using ColumnDefinition = Microsoft.UI.Xaml.Controls.ColumnDefinition;
using RowDefinition = Microsoft.UI.Xaml.Controls.RowDefinition;
using GridLength = Microsoft.UI.Xaml.GridLength;
using GridUnitType = Microsoft.UI.Xaml.GridUnitType;
using FontWeights = Microsoft.UI.Text.FontWeights;
using ListViewSelectionMode = Microsoft.UI.Xaml.Controls.ListViewSelectionMode;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using SolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using Visibility = Microsoft.UI.Xaml.Visibility;

namespace InfiniteSky.App.Platforms.Windows;

internal static class WindowsSubfolderPickerDialog
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);
    private static WeakReference<Microsoft.Maui.Controls.VisualElement>? _anchorRef;

    public static void SetAnchor(Microsoft.Maui.Controls.VisualElement? element)
    {
        _anchorRef = element != null ? new WeakReference<Microsoft.Maui.Controls.VisualElement>(element) : null;
    }

    private sealed class CrumbItem
    {
        public string Label { get; init; } = string.Empty;
        public string? FullPath { get; init; }
        public override string ToString() => Label;
    }

    private enum RowKind
    {
        ActionAllIn,
        ParentFolder,
        LeafFolder,
        SearchHit,
        EmptyState
    }

    private sealed class ListRowEntry
    {
        public RowKind Kind { get; init; }
        public string PrimaryText { get; init; } = string.Empty;
        public string? SecondaryText { get; init; }
        public string? FullPath { get; init; }
        public int TrackCount { get; init; }
        public int RowIndex { get; init; }
        public int RootGroupIndex { get; init; }
        public bool IsSelected { get; init; }
        public bool IsParentFolder { get; init; }
    }

    public static async Task<SubfolderPickerResult?> ShowAsync(SubfolderPickerRequest request, CancellationToken ct = default)
    {
        if (!await DialogGate.WaitAsync(0, ct).ConfigureAwait(false))
            return new SubfolderPickerResult { Cancelled = true };

        try
        {
            return await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var winUiWindow = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
                var fallbackXamlRoot = winUiWindow?.Content?.XamlRoot;

                FrameworkElement? anchorElement = null;
                if (_anchorRef != null && _anchorRef.TryGetTarget(out var mauiAnchor))
                {
                    if (mauiAnchor.Handler?.PlatformView is FrameworkElement fe && fe.IsLoaded && fe.XamlRoot != null)
                    {
                        anchorElement = fe;
                    }
                }

                if (anchorElement == null && fallbackXamlRoot == null)
                    return null;

                var isDark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
                var elementTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
                var brushes = ThemeBrushes.Resolve(isDark);

                var tcs = new TaskCompletionSource<SubfolderPickerResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
                string? currentCrumbPath = request.InitialCrumbPath;
                string searchQuery = string.Empty;
                List<SubfolderFlatSearchItem> currentSearchHits = new();
                Action? closeHost = null;

                void Complete(SubfolderPickerResult result)
                {
                    if (tcs.TrySetResult(result))
                    {
                        closeHost?.Invoke();
                    }
                }

                // Root container for Flyout or ContentDialog fallback
                var rootGrid = new WinUiGrid
                {
                    MinWidth = 360,
                    MaxWidth = 420,
                    RowSpacing = 0,
                    Background = brushes.SurfaceBg
                };
                rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header: BreadcrumbBar + AutoSuggestBox
                rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Divider
                rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // ListView
                rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Divider
                rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

                var headerStack = new StackPanel
                {
                    Padding = new WinUiThickness(10, 10, 10, 8),
                    Spacing = 8
                };

                var breadcrumbBar = new BreadcrumbBar
                {
                    FontSize = 12.5,
                    Margin = new WinUiThickness(2, 0, 2, 0)
                };
                headerStack.Children.Add(breadcrumbBar);

                var searchBox = new AutoSuggestBox
                {
                    PlaceholderText = "Search all levels…",
                    QueryIcon = new SymbolIcon(Symbol.Find),
                    FontSize = 12.5,
                    HorizontalAlignment = WinUiHorizontalAlignment.Stretch
                };
                headerStack.Children.Add(searchBox);
                rootGrid.Children.Add(headerStack);

                var topDivider = new Rectangle
                {
                    Height = 1,
                    Fill = brushes.Divider,
                    HorizontalAlignment = WinUiHorizontalAlignment.Stretch
                };
                WinUiGrid.SetRow(topDivider, 1);
                rootGrid.Children.Add(topDivider);

                var listView = new WinUiListView
                {
                    SelectionMode = ListViewSelectionMode.None,
                    IsItemClickEnabled = false,
                    ShowsScrollingPlaceholders = false,
                    MaxHeight = 320,
                    Padding = new WinUiThickness(6, 6, 6, 6)
                };
                WinUiGrid.SetRow(listView, 2);
                rootGrid.Children.Add(listView);

                var bottomDivider = new Rectangle
                {
                    Height = 1,
                    Fill = brushes.Divider,
                    HorizontalAlignment = WinUiHorizontalAlignment.Stretch
                };
                WinUiGrid.SetRow(bottomDivider, 3);
                rootGrid.Children.Add(bottomDivider);

                // Footer strip: active path hint + optional Clear button
                var footerGrid = new WinUiGrid
                {
                    Padding = new WinUiThickness(12, 6, 10, 6),
                    Background = brushes.FooterBg,
                    ColumnSpacing = 8
                };
                footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var footerText = new TextBlock
                {
                    FontSize = 11.5,
                    Foreground = brushes.TextSecondary,
                    VerticalAlignment = WinUiVerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                footerGrid.Children.Add(footerText);

                var clearBtn = new WinUiButton
                {
                    Content = "Clear",
                    FontSize = 11.5,
                    Padding = new WinUiThickness(8, 2, 8, 2),
                    MinHeight = 0,
                    MinWidth = 0,
                    Background = brushes.Transparent,
                    BorderThickness = new WinUiThickness(0),
                    Foreground = brushes.AccentText,
                    Visibility = string.IsNullOrWhiteSpace(request.SelectedFolderPath)
                        ? Visibility.Collapsed
                        : Visibility.Visible
                };
                clearBtn.Click += (_, _) => Complete(new SubfolderPickerResult
                {
                    Cancelled = false,
                    IsAllSubfolders = true,
                    SelectedFolderPath = null,
                    SelectedDisplayName = "All subfolders"
                });
                WinUiGrid.SetColumn(clearBtn, 1);
                footerGrid.Children.Add(clearBtn);

                WinUiGrid.SetRow(footerGrid, 4);
                rootGrid.Children.Add(footerGrid);

                var rows = new List<ListRowEntry>();

                void RenderList()
                {
                    rows.Clear();
                    var q = searchQuery.Trim();
                    bool isSearching = !string.IsNullOrEmpty(q);

                    breadcrumbBar.Visibility = isSearching ? Visibility.Collapsed : Visibility.Visible;

                    if (isSearching)
                    {
                        currentSearchHits = SubfolderTreeBuilder.SearchFlat(request.RootNode, q);
                        if (currentSearchHits.Count == 0)
                        {
                            rows.Add(new ListRowEntry
                            {
                                Kind = RowKind.EmptyState,
                                PrimaryText = $"No subfolders match “{q}”."
                            });
                        }
                        else
                        {
                            for (int i = 0; i < currentSearchHits.Count; i++)
                            {
                                var hit = currentSearchHits[i];
                                var isSel = !string.IsNullOrWhiteSpace(request.SelectedFolderPath) &&
                                            PathsEqual(request.SelectedFolderPath, hit.FullPath);
                                rows.Add(new ListRowEntry
                                {
                                    Kind = RowKind.SearchHit,
                                    PrimaryText = hit.LeafName,
                                    SecondaryText = hit.ParentRelativePath,
                                    FullPath = hit.FullPath,
                                    TrackCount = hit.TrackCount,
                                    RowIndex = i,
                                    RootGroupIndex = hit.RootGroupIndex,
                                    IsSelected = isSel,
                                    IsParentFolder = hit.IsParentFolder
                                });
                            }
                        }

                        footerText.Text = currentSearchHits.Count == 1
                            ? "1 matching folder · Enter selects first"
                            : $"{currentSearchHits.Count} matching folders · Enter selects first";
                    }
                    else
                    {
                        currentSearchHits.Clear();
                        var trail = SubfolderTreeBuilder.GetBreadcrumbTrail(request.RootNode, currentCrumbPath);
                        var crumbs = trail.Select(n => new CrumbItem
                        {
                            Label = string.IsNullOrWhiteSpace(n.FullPath) ? "All" : n.Name,
                            FullPath = n.FullPath
                        }).ToList();
                        breadcrumbBar.ItemsSource = crumbs;

                        var currentNode = trail[^1];
                        bool isAtRoot = string.IsNullOrWhiteSpace(currentNode.FullPath);
                        bool actionSelected = isAtRoot
                            ? string.IsNullOrWhiteSpace(request.SelectedFolderPath)
                            : PathsEqual(request.SelectedFolderPath, currentNode.FullPath);

                        rows.Add(new ListRowEntry
                        {
                            Kind = RowKind.ActionAllIn,
                            PrimaryText = isAtRoot ? "All subfolders" : $"All in {currentNode.Name}",
                            FullPath = currentNode.FullPath,
                            TrackCount = currentNode.TotalTrackCount,
                            RowIndex = 0,
                            IsSelected = actionSelected
                        });

                        for (int i = 0; i < currentNode.Children.Count; i++)
                        {
                            var child = currentNode.Children[i];
                            bool isSel = PathsEqual(request.SelectedFolderPath, child.FullPath);
                            rows.Add(new ListRowEntry
                            {
                                Kind = child.HasChildren ? RowKind.ParentFolder : RowKind.LeafFolder,
                                PrimaryText = child.Name,
                                FullPath = child.FullPath,
                                TrackCount = child.TotalTrackCount,
                                RowIndex = i,
                                RootGroupIndex = child.RootGroupIndex,
                                IsSelected = isSel,
                                IsParentFolder = child.HasChildren
                            });
                        }

                        footerText.Text = isAtRoot
                            ? $"{request.TotalLeafFolderCount} subfolders · click a parent to drill in"
                            : currentNode.RelativePath;
                        ToolTipService.SetToolTip(footerText, currentNode.FullPath ?? "All configured source folders");
                    }

                    // Populate ListView directly with styled row elements so App.xaml's
                    // transparent ListViewItem overrides never hide hover/selection/tinting.
                    listView.Items.Clear();
                    foreach (var entry in rows)
                    {
                        var container = BuildRowElement(entry, brushes,
                            onAction: () => HandleRowClick(entry));
                        listView.Items.Add(container);
                    }
                }

                void HandleRowClick(ListRowEntry entry)
                {
                    switch (entry.Kind)
                    {
                        case RowKind.ActionAllIn:
                            Complete(new SubfolderPickerResult
                            {
                                Cancelled = false,
                                IsAllSubfolders = string.IsNullOrWhiteSpace(entry.FullPath),
                                SelectedFolderPath = string.IsNullOrWhiteSpace(entry.FullPath) ? null : entry.FullPath,
                                SelectedDisplayName = entry.PrimaryText
                            });
                            break;

                        case RowKind.ParentFolder:
                            currentCrumbPath = entry.FullPath;
                            RenderList();
                            if (listView.Items.Count > 0)
                                listView.ScrollIntoView(listView.Items[0]);
                            break;

                        case RowKind.LeafFolder:
                        case RowKind.SearchHit:
                            Complete(new SubfolderPickerResult
                            {
                                Cancelled = false,
                                IsAllSubfolders = false,
                                SelectedFolderPath = entry.FullPath,
                                SelectedDisplayName = entry.PrimaryText
                            });
                            break;
                    }
                }

                breadcrumbBar.ItemClicked += (_, args) =>
                {
                    if (args.Item is CrumbItem crumb)
                    {
                        currentCrumbPath = crumb.FullPath;
                        RenderList();
                        if (listView.Items.Count > 0)
                            listView.ScrollIntoView(listView.Items[0]);
                    }
                };

                searchBox.TextChanged += (sender, args) =>
                {
                    if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                    {
                        searchQuery = sender.Text ?? string.Empty;
                        RenderList();
                    }
                };

                searchBox.QuerySubmitted += (_, _) =>
                {
                    if (currentSearchHits.Count > 0)
                    {
                        var first = currentSearchHits[0];
                        Complete(new SubfolderPickerResult
                        {
                            Cancelled = false,
                            IsAllSubfolders = false,
                            SelectedFolderPath = first.FullPath,
                            SelectedDisplayName = first.LeafName
                        });
                    }
                };

                RenderList();

                // Prefer anchored native WinUI 3 Flyout; fall back to ContentDialog if no anchor is loaded.
                if (anchorElement != null)
                {
                    var presenterStyle = new Microsoft.UI.Xaml.Style(typeof(FlyoutPresenter));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.PaddingProperty, new WinUiThickness(0)));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.BorderThicknessProperty, new WinUiThickness(1)));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.CornerRadiusProperty, new WinUiCornerRadius(8)));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MinWidthProperty, 360d));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.MaxWidthProperty, 420d));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(Control.BackgroundProperty, brushes.SurfaceBg));
                    presenterStyle.Setters.Add(new Microsoft.UI.Xaml.Setter(FrameworkElement.RequestedThemeProperty, elementTheme));

                    var flyout = new Flyout
                    {
                        Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                        Content = rootGrid,
                        FlyoutPresenterStyle = presenterStyle
                    };

                    closeHost = () =>
                    {
                        try { flyout.Hide(); } catch { }
                    };

                    flyout.Opened += (_, _) =>
                    {
                        try
                        {
                            searchBox.Focus(FocusState.Programmatic);
                        }
                        catch { }
                    };

                    flyout.Closed += (_, _) =>
                    {
                        tcs.TrySetResult(new SubfolderPickerResult { Cancelled = true });
                    };

                    using var cancelReg = ct.CanBeCanceled
                        ? ct.Register(() => MainThread.BeginInvokeOnMainThread(() => Complete(new SubfolderPickerResult { Cancelled = true })))
                        : default;

                    var showOptions = new FlyoutShowOptions
                    {
                        Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                        ShowMode = FlyoutShowMode.Standard
                    };
                    flyout.ShowAt(anchorElement, showOptions);
                    return await tcs.Task;
                }

                // Fallback ContentDialog when invoked without an anchored control (e.g., before layout completes)
                var dialog = new ContentDialog
                {
                    XamlRoot = fallbackXamlRoot,
                    RequestedTheme = elementTheme,
                    Title = request.Title,
                    Content = rootGrid,
                    CloseButtonText = "Close",
                    DefaultButton = ContentDialogButton.None
                };

                closeHost = () =>
                {
                    try { dialog.Hide(); } catch { }
                };

                dialog.Opened += (_, _) =>
                {
                    try { searchBox.Focus(FocusState.Programmatic); } catch { }
                };

                using var dialogCancelReg = ct.CanBeCanceled
                    ? ct.Register(() => MainThread.BeginInvokeOnMainThread(() => Complete(new SubfolderPickerResult { Cancelled = true })))
                    : default;

                await dialog.ShowAsync();
                tcs.TrySetResult(new SubfolderPickerResult { Cancelled = true });
                return await tcs.Task;
            });
        }
        finally
        {
            DialogGate.Release();
        }
    }

    private static FrameworkElement BuildRowElement(ListRowEntry entry, ThemeBrushes brushes, Action onAction)
    {
        if (entry.Kind == RowKind.EmptyState)
        {
            return new TextBlock
            {
                Text = entry.PrimaryText,
                FontSize = 12.5,
                Foreground = brushes.TextSecondary,
                TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
                Margin = new WinUiThickness(12, 22, 12, 22),
                TextWrapping = TextWrapping.Wrap
            };
        }

        Microsoft.UI.Xaml.Media.Brush ResolveRestBrush()
        {
            if (entry.IsSelected)
                return brushes.RowSelected;

            return entry.Kind switch
            {
                RowKind.ActionAllIn => brushes.ActionRow,
                RowKind.ParentFolder => entry.RowIndex % 2 == 1 ? brushes.ParentRow : brushes.AltRow,
                RowKind.LeafFolder => entry.RowIndex % 2 == 1 ? brushes.AltRow : brushes.Transparent,
                RowKind.SearchHit => brushes.GroupTints[Math.Abs(entry.RootGroupIndex) % brushes.GroupTints.Length],
                _ => brushes.Transparent
            };
        }

        var restBrush = ResolveRestBrush();

        var outerWrapper = new StackPanel { Spacing = 0 };

        var contentGrid = new WinUiGrid
        {
            ColumnSpacing = 10,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var glyph = entry.Kind switch
        {
            RowKind.ActionAllIn => "\uE8F1", // Library
            RowKind.ParentFolder => "\uED25", // OpenFolderHorizontal
            RowKind.SearchHit => entry.IsParentFolder ? "\uED25" : "\uE8B7",
            _ => "\uE8B7" // Folder
        };

        var iconColor = entry.Kind == RowKind.ActionAllIn || entry.IsSelected
            ? brushes.AccentText
            : brushes.FolderColor;

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = iconColor,
            VerticalAlignment = WinUiVerticalAlignment.Center,
            HorizontalAlignment = WinUiHorizontalAlignment.Center
        };
        contentGrid.Children.Add(icon);

        var textStack = new StackPanel
        {
            Orientation = WinUiOrientation.Vertical,
            Spacing = 1,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };

        var primaryText = new TextBlock
        {
            Text = entry.PrimaryText,
            FontSize = 12.5,
            FontWeight = entry.Kind is RowKind.ActionAllIn or RowKind.ParentFolder || entry.IsSelected
                ? FontWeights.SemiBold
                : FontWeights.Normal,
            Foreground = brushes.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        textStack.Children.Add(primaryText);

        if (!string.IsNullOrWhiteSpace(entry.SecondaryText))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = entry.SecondaryText,
                FontSize = 11.5,
                Foreground = brushes.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        WinUiGrid.SetColumn(textStack, 1);
        contentGrid.Children.Add(textStack);

        var trailingStack = new StackPanel
        {
            Orientation = WinUiOrientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = WinUiVerticalAlignment.Center
        };

        trailingStack.Children.Add(new TextBlock
        {
            Text = entry.TrackCount.ToString(),
            FontSize = 11.5,
            FontWeight = entry.Kind == RowKind.ActionAllIn ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = entry.Kind == RowKind.ActionAllIn ? brushes.AccentText : brushes.TextSecondary,
            VerticalAlignment = WinUiVerticalAlignment.Center
        });

        if (entry.Kind == RowKind.ParentFolder)
        {
            trailingStack.Children.Add(new FontIcon
            {
                Glyph = "\uE76C", // ChevronRightSmall
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = brushes.TextSecondary,
                VerticalAlignment = WinUiVerticalAlignment.Center
            });
        }

        WinUiGrid.SetColumn(trailingStack, 2);
        contentGrid.Children.Add(trailingStack);

        var pillContainer = new WinUiGrid();
        pillContainer.Children.Add(contentGrid);

        if (entry.IsSelected)
        {
            pillContainer.Children.Add(new Rectangle
            {
                Width = 3,
                Height = 16,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = brushes.AccentFill,
                HorizontalAlignment = WinUiHorizontalAlignment.Left,
                VerticalAlignment = WinUiVerticalAlignment.Center,
                Margin = new WinUiThickness(-8, 0, 0, 0)
            });
        }

        var rowBorder = new WinUiBorder
        {
            Background = restBrush,
            CornerRadius = new WinUiCornerRadius(4),
            Padding = entry.Kind == RowKind.SearchHit
                ? new WinUiThickness(10, 6, 10, 6)
                : new WinUiThickness(10, 7, 10, 7),
            Margin = new WinUiThickness(0, 1, 0, 1),
            Child = pillContainer
        };

        if (!string.IsNullOrWhiteSpace(entry.FullPath))
        {
            ToolTipService.SetToolTip(rowBorder, entry.FullPath);
        }

        rowBorder.PointerEntered += (_, _) =>
        {
            if (!entry.IsSelected)
                rowBorder.Background = brushes.RowHover;
        };
        rowBorder.PointerExited += (_, _) => rowBorder.Background = restBrush;
        rowBorder.Tapped += (_, _) => onAction();

        outerWrapper.Children.Add(rowBorder);

        if (entry.Kind == RowKind.ActionAllIn)
        {
            outerWrapper.Children.Add(new Rectangle
            {
                Height = 1,
                Fill = brushes.Divider,
                HorizontalAlignment = WinUiHorizontalAlignment.Stretch,
                Margin = new WinUiThickness(4, 3, 4, 3)
            });
        }

        return outerWrapper;
    }

    private static bool PathsEqual(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        var normA = a.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normB = b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ThemeBrushes
    {
        public required Microsoft.UI.Xaml.Media.Brush Transparent { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush SurfaceBg { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush FooterBg { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AltRow { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush ParentRow { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush ActionRow { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush RowHover { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush RowSelected { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AccentFill { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush AccentText { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush FolderColor { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush TextPrimary { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush TextSecondary { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush Divider { get; init; }
        public required Microsoft.UI.Xaml.Media.Brush[] GroupTints { get; init; }

        public static ThemeBrushes Resolve(bool isDark)
        {
            var themeKey = isDark ? "Dark" : "Light";
            var dict = FindThemeDictionary(themeKey);

            Microsoft.UI.Xaml.Media.Brush Lookup(string key, WinUiColor fallback)
            {
                if (dict != null && dict.TryGetValue(key, out var val) && val is Microsoft.UI.Xaml.Media.Brush b)
                    return b;
                if (WinUiApp.Current?.Resources != null &&
                    WinUiApp.Current.Resources.TryGetValue(key, out var appVal) &&
                    appVal is Microsoft.UI.Xaml.Media.Brush appBrush)
                {
                    return appBrush;
                }
                return new SolidColorBrush(fallback);
            }

            if (isDark)
            {
                return new ThemeBrushes
                {
                    Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    SurfaceBg = Lookup("SolidBackgroundFillColorTertiaryBrush", WinUiColor.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),
                    FooterBg = Lookup("LayerOnMicaBaseAltFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0x24, 0x24, 0x24)),
                    AltRow = Lookup("SubtleFillColorSecondaryBrush", WinUiColor.FromArgb(0x0B, 0xFF, 0xFF, 0xFF)),
                    ParentRow = new SolidColorBrush(WinUiColor.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                    ActionRow = new SolidColorBrush(WinUiColor.FromArgb(0x22, 0x14, 0xB8, 0xA6)),
                    RowHover = Lookup("SubtleFillColorTertiaryBrush", WinUiColor.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                    RowSelected = Lookup("ControlFillColorSecondaryBrush", WinUiColor.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
                    AccentFill = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0x14, 0xB8, 0xA6)),
                    AccentText = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0x2D, 0xD4, 0xBF)),
                    FolderColor = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0xE3, 0xB3, 0x41)),
                    TextPrimary = Lookup("TextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0xF2, 0xF2, 0xF2)),
                    TextSecondary = Lookup("TextFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0xB8, 0xB8, 0xB8)),
                    Divider = Lookup("DividerStrokeColorDefaultBrush", WinUiColor.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
                    GroupTints = new Microsoft.UI.Xaml.Media.Brush[]
                    {
                        new SolidColorBrush(WinUiColor.FromArgb(0x1C, 0x14, 0xB8, 0xA6)), // teal
                        new SolidColorBrush(WinUiColor.FromArgb(0x1A, 0x38, 0xBD, 0xF8)), // sky
                        new SolidColorBrush(WinUiColor.FromArgb(0x1C, 0xA7, 0x8B, 0xFA)), // violet
                        new SolidColorBrush(WinUiColor.FromArgb(0x1C, 0xF5, 0x9E, 0x0B))  // amber
                    }
                };
            }

            return new ThemeBrushes
            {
                Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                SurfaceBg = Lookup("SolidBackgroundFillColorBaseBrush", WinUiColor.FromArgb(0xFF, 0xFC, 0xFC, 0xFC)),
                FooterBg = Lookup("LayerOnMicaBaseAltFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0xF4, 0xF4, 0xF4)),
                AltRow = Lookup("SubtleFillColorSecondaryBrush", WinUiColor.FromArgb(0x08, 0x00, 0x00, 0x00)),
                ParentRow = new SolidColorBrush(WinUiColor.FromArgb(0x0C, 0x0F, 0x17, 0x2A)),
                ActionRow = new SolidColorBrush(WinUiColor.FromArgb(0x16, 0x0D, 0x94, 0x88)),
                RowHover = Lookup("SubtleFillColorTertiaryBrush", WinUiColor.FromArgb(0x0E, 0x00, 0x00, 0x00)),
                RowSelected = Lookup("ControlFillColorSecondaryBrush", WinUiColor.FromArgb(0x13, 0x00, 0x00, 0x00)),
                AccentFill = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0x0D, 0x94, 0x88)),
                AccentText = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0x0D, 0x94, 0x88)),
                FolderColor = new SolidColorBrush(WinUiColor.FromArgb(0xFF, 0xC7, 0x92, 0x2E)),
                TextPrimary = Lookup("TextFillColorPrimaryBrush", WinUiColor.FromArgb(0xFF, 0x1A, 0x1A, 0x1A)),
                TextSecondary = Lookup("TextFillColorSecondaryBrush", WinUiColor.FromArgb(0xFF, 0x5C, 0x5C, 0x5C)),
                Divider = Lookup("DividerStrokeColorDefaultBrush", WinUiColor.FromArgb(0x14, 0x00, 0x00, 0x00)),
                GroupTints = new Microsoft.UI.Xaml.Media.Brush[]
                {
                    new SolidColorBrush(WinUiColor.FromArgb(0x12, 0x0D, 0x94, 0x88)), // teal
                    new SolidColorBrush(WinUiColor.FromArgb(0x12, 0x02, 0x84, 0xC7)), // sky
                    new SolidColorBrush(WinUiColor.FromArgb(0x11, 0x7C, 0x3A, 0xED)), // violet
                    new SolidColorBrush(WinUiColor.FromArgb(0x13, 0xD9, 0x77, 0x06))  // amber
                }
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
