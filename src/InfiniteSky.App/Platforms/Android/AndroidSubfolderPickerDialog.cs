using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Style;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.Core.Content;
using AndroidX.Core.Graphics;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Color;
using Google.Android.Material.Divider;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Services.Scanner;
using Java.Lang;
using AColor = Android.Graphics.Color;
using AOrientation = Android.Widget.Orientation;
using AView = Android.Views.View;
using Math = System.Math;

namespace InfiniteSky.App.Platforms.Android;

internal static class AndroidSubfolderPickerDialog
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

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

    private sealed class M3Palette
    {
        public required AColor SurfaceContainerLow { get; init; }
        public required AColor SurfaceContainer { get; init; }
        public required AColor SurfaceContainerHigh { get; init; }
        public required AColor Primary { get; init; }
        public required AColor PrimaryContainer { get; init; }
        public required AColor OnPrimaryContainer { get; init; }
        public required AColor OnSurface { get; init; }
        public required AColor OnSurfaceVariant { get; init; }
        public required AColor OutlineVariant { get; init; }
        public required AColor ActionRowBg { get; init; }
        public required AColor ParentRowBg { get; init; }
        public required AColor[] GroupTints { get; init; }

        public static M3Palette Resolve(Context context, bool isDark)
        {
            AColor Get(int attr, int lightFallback, int darkFallback)
            {
                var fallback = isDark ? darkFallback : lightFallback;
                return new AColor(MaterialColors.GetColor(context, attr, fallback));
            }

            var surfaceLow = Get(Resource.Attribute.colorSurfaceContainerLow, unchecked((int)0xFFF7F9FA), unchecked((int)0xFF1D2224));
            var surface = Get(Resource.Attribute.colorSurfaceContainer, unchecked((int)0xFFEDF2F2), unchecked((int)0xFF252B2E));
            var surfaceHigh = Get(Resource.Attribute.colorSurfaceContainerHigh, unchecked((int)0xFFE7EDED), unchecked((int)0xFF2B3234));
            var primary = isDark
                ? new AColor(0x14, 0xB8, 0xA6)
                : new AColor(0x0D, 0x94, 0x88);
            var primaryContainer = isDark
                ? new AColor(0x16, 0x40, 0x3C)
                : new AColor(0xCF, 0xEC, 0xE8);
            var onPrimaryContainer = isDark
                ? new AColor(0x86, 0xE5, 0xD8)
                : new AColor(0x06, 0x4E, 0x47);
            var onSurface = Get(Resource.Attribute.colorOnSurface, unchecked((int)0xFF191C1C), unchecked((int)0xFFE6ECEC));
            var onSurfaceVariant = Get(Resource.Attribute.colorOnSurfaceVariant, unchecked((int)0xFF5D6766), unchecked((int)0xFF9BA7A6));
            var outlineVariant = Get(Resource.Attribute.colorOutlineVariant, unchecked((int)0xFFDCE2E2), unchecked((int)0xFF32393B));

            var actionBg = new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), primary.ToArgb(), isDark ? 0.14f : 0.085f));
            var parentBg = new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), surfaceHigh.ToArgb(), isDark ? 0.72f : 0.65f));

            float groupRatio = isDark ? 0.13f : 0.08f;
            var groupTints = new[]
            {
                new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), AColor.Rgb(0x0D, 0x94, 0x88).ToArgb(), groupRatio)), // teal
                new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), AColor.Rgb(0x02, 0x84, 0xC7).ToArgb(), groupRatio)), // sky
                new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), AColor.Rgb(0x7C, 0x3A, 0xED).ToArgb(), groupRatio)), // violet
                new AColor(ColorUtils.BlendARGB(surfaceLow.ToArgb(), AColor.Rgb(0xD9, 0x77, 0x06).ToArgb(), groupRatio))  // amber
            };

            return new M3Palette
            {
                SurfaceContainerLow = surfaceLow,
                SurfaceContainer = surface,
                SurfaceContainerHigh = surfaceHigh,
                Primary = primary,
                PrimaryContainer = primaryContainer,
                OnPrimaryContainer = onPrimaryContainer,
                OnSurface = onSurface,
                OnSurfaceVariant = onSurfaceVariant,
                OutlineVariant = outlineVariant,
                ActionRowBg = actionBg,
                ParentRowBg = parentBg,
                GroupTints = groupTints
            };
        }
    }

    public static async Task<SubfolderPickerResult?> ShowAsync(SubfolderPickerRequest request, CancellationToken ct = default)
    {
        if (!await DialogGate.WaitAsync(0, ct).ConfigureAwait(false))
            return new SubfolderPickerResult { Cancelled = true };

        try
        {
            return await MainThread.InvokeOnMainThreadAsync(() => ShowInternalAsync(request, ct));
        }
        finally
        {
            DialogGate.Release();
        }
    }

    private static Task<SubfolderPickerResult?> ShowInternalAsync(SubfolderPickerRequest request, CancellationToken ct)
    {
        var activity = Platform.CurrentActivity;
        if (activity == null || activity.IsFinishing || activity.IsDestroyed)
            return Task.FromResult<SubfolderPickerResult?>(null);

        var isDark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
        var themeResId = isDark
            ? Resource.Style.Theme_Material3_Dark_BottomSheetDialog
            : Resource.Style.Theme_Material3_Light_BottomSheetDialog;

        var dialog = new BottomSheetDialog(activity, themeResId);
        dialog.Window?.SetSoftInputMode(SoftInput.AdjustResize);

        var ctx = dialog.Context;
        var palette = M3Palette.Resolve(ctx, isDark);
        var tcs = new TaskCompletionSource<SubfolderPickerResult?>(TaskCreationOptions.RunContinuationsAsynchronously);

        string? currentCrumbPath = request.InitialCrumbPath;
        string searchQuery = string.Empty;
        List<SubfolderFlatSearchItem> currentSearchHits = new();
        var entries = new List<ListRowEntry>();

        void Complete(SubfolderPickerResult result)
        {
            if (tcs.TrySetResult(result))
            {
                try
                {
                    if (dialog.IsShowing)
                        dialog.Dismiss();
                }
                catch
                {
                    // Ignore dismiss race.
                }
            }
        }

        // Root vertical sheet container
        var root = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Vertical,
            LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        root.SetBackgroundColor(palette.SurfaceContainerLow);

        // Native Material 3 drag handle
        root.AddView(new BottomSheetDragHandleView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        });

        // Header row: optional Back arrow + Title + Reset / count
        var headerRow = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        headerRow.SetGravity(GravityFlags.CenterVertical);
        headerRow.SetPadding(Dp(ctx, 12), Dp(ctx, 0), Dp(ctx, 16), Dp(ctx, 10));

        var backButton = new global::Android.Widget.ImageButton(ctx)
        {
            Visibility = ViewStates.Gone,
            ContentDescription = "Back",
            LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 40), Dp(ctx, 40))
            {
                RightMargin = Dp(ctx, 4)
            }
        };
        backButton.SetBackgroundColor(AColor.Transparent);
        backButton.Foreground = ResolveBorderlessRipple(ctx);
        backButton.SetScaleType(ImageView.ScaleType.CenterInside);
        var backDrawable = ContextCompat.GetDrawable(ctx, Resource.Drawable.ic_subfolder_back)?.Mutate();
        if (backDrawable != null)
        {
            backDrawable.SetTint(palette.OnSurface.ToArgb());
            backButton.SetImageDrawable(backDrawable);
        }
        headerRow.AddView(backButton);

        var titleView = new TextView(ctx)
        {
            Text = request.Title,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        titleView.SetTextSize(ComplexUnitType.Sp, 18);
        titleView.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        titleView.SetTextColor(palette.OnSurface);
        titleView.SetPadding(Dp(ctx, 6), 0, 0, 0);
        headerRow.AddView(titleView);

        bool hasSelection = !string.IsNullOrWhiteSpace(request.SelectedFolderPath);
        if (hasSelection)
        {
            var resetButton = new TextView(ctx)
            {
                Text = "Reset",
                Clickable = true,
                Focusable = true,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            };
            resetButton.SetTextSize(ComplexUnitType.Sp, 13);
            resetButton.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
            resetButton.SetTextColor(palette.Primary);
            resetButton.SetPadding(Dp(ctx, 12), Dp(ctx, 6), Dp(ctx, 12), Dp(ctx, 6));
            resetButton.Foreground = ResolveSelectableRipple(ctx);
            resetButton.Click += (_, _) => Complete(new SubfolderPickerResult
            {
                Cancelled = false,
                IsAllSubfolders = true,
                SelectedFolderPath = null,
                SelectedDisplayName = "All subfolders"
            });
            headerRow.AddView(resetButton);
        }
        else
        {
            var countView = new TextView(ctx)
            {
                Text = $"{request.TotalLeafFolderCount} folders",
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            };
            countView.SetTextSize(ComplexUnitType.Sp, 12);
            countView.SetTextColor(palette.OnSurfaceVariant);
            headerRow.AddView(countView);
        }
        root.AddView(headerRow);

        // Material 3 pill SearchBar (44dp height, 22dp corner radius)
        var searchContainer = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(ctx, 44))
            {
                LeftMargin = Dp(ctx, 16),
                RightMargin = Dp(ctx, 16),
                BottomMargin = Dp(ctx, 10)
            }
        };
        searchContainer.SetGravity(GravityFlags.CenterVertical);
        searchContainer.SetPadding(Dp(ctx, 14), 0, Dp(ctx, 6), 0);
        var searchBg = new GradientDrawable();
        searchBg.SetShape(ShapeType.Rectangle);
        searchBg.SetCornerRadius(Dp(ctx, 22));
        searchBg.SetColor(palette.SurfaceContainerHigh.ToArgb());
        searchContainer.Background = searchBg;

        var searchIcon = new ImageView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 20), Dp(ctx, 20))
            {
                RightMargin = Dp(ctx, 10)
            }
        };
        var searchDrawable = ContextCompat.GetDrawable(ctx, Resource.Drawable.ic_subfolder_search)?.Mutate();
        if (searchDrawable != null)
        {
            searchDrawable.SetTint(palette.OnSurfaceVariant.ToArgb());
            searchIcon.SetImageDrawable(searchDrawable);
        }
        searchContainer.AddView(searchIcon);

        var searchInput = new EditText(ctx)
        {
            Hint = "Search all levels",
            ImeOptions = ImeAction.Search,
            InputType = InputTypes.ClassText | InputTypes.TextVariationFilter,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f)
        };
        searchInput.SetSingleLine(true);
        searchInput.Background = null;
        searchInput.SetTextSize(ComplexUnitType.Sp, 14);
        searchInput.SetTextColor(palette.OnSurface);
        searchInput.SetHintTextColor(palette.OnSurfaceVariant);
        searchInput.SetPadding(0, 0, 0, 0);
        searchContainer.AddView(searchInput);

        var clearSearchBtn = new global::Android.Widget.ImageButton(ctx)
        {
            Visibility = ViewStates.Gone,
            ContentDescription = "Clear search",
            LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 36), Dp(ctx, 36))
        };
        clearSearchBtn.SetBackgroundColor(AColor.Transparent);
        clearSearchBtn.Foreground = ResolveBorderlessRipple(ctx);
        clearSearchBtn.SetScaleType(ImageView.ScaleType.CenterInside);
        var closeDrawable = ContextCompat.GetDrawable(ctx, Resource.Drawable.ic_subfolder_close)?.Mutate();
        if (closeDrawable != null)
        {
            closeDrawable.SetTint(palette.OnSurfaceVariant.ToArgb());
            clearSearchBtn.SetImageDrawable(closeDrawable);
        }
        searchContainer.AddView(clearSearchBtn);
        root.AddView(searchContainer);

        // Horizontal scrollable breadcrumb pill strip
        var crumbScroll = new HorizontalScrollView(ctx)
        {
            HorizontalScrollBarEnabled = false,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = Dp(ctx, 8)
            }
        };
        crumbScroll.SetClipToPadding(false);
        crumbScroll.SetPadding(Dp(ctx, 16), 0, Dp(ctx, 16), 0);

        var crumbRow = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        };
        crumbRow.SetGravity(GravityFlags.CenterVertical);
        crumbScroll.AddView(crumbRow);
        root.AddView(crumbScroll);

        // Divider above scrollable list
        root.AddView(CreateDivider(ctx, palette.OutlineVariant));

        // Scrollable RecyclerView capped at ~62% of screen height
        var displayMetrics = ctx.Resources?.DisplayMetrics;
        var screenHeightPx = displayMetrics?.HeightPixels ?? Dp(ctx, 720);
        var maxListHeightPx = (int)(screenHeightPx * 0.62);

        var recycler = new RecyclerView(ctx)
        {
            NestedScrollingEnabled = true,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        var layoutManager = new LinearLayoutManager(ctx);
        recycler.SetLayoutManager(layoutManager);
        recycler.SetClipToPadding(false);
        recycler.SetPadding(0, 0, 0, Dp(ctx, 16));

        Action? refreshState = null;

        var adapter = new SubfolderAdapter(ctx, palette, entries, () => searchQuery, entry =>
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
                    refreshState?.Invoke();
                    recycler.ScrollToPosition(0);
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
        });
        recycler.SetAdapter(adapter);

        var listContainer = new MaxHeightFrameLayout(ctx, maxListHeightPx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        listContainer.AddView(recycler);
        root.AddView(listContainer);

        refreshState = () =>
        {
            var q = searchQuery.Trim();
            bool isSearching = !string.IsNullOrEmpty(q);
            clearSearchBtn.Visibility = isSearching ? ViewStates.Visible : ViewStates.Gone;
            crumbScroll.Visibility = isSearching ? ViewStates.Gone : ViewStates.Visible;
            entries.Clear();

            if (isSearching)
            {
                backButton.Visibility = ViewStates.Gone;
                currentSearchHits = SubfolderTreeBuilder.SearchFlat(request.RootNode, q);
                if (currentSearchHits.Count == 0)
                {
                    entries.Add(new ListRowEntry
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
                        entries.Add(new ListRowEntry
                        {
                            Kind = RowKind.SearchHit,
                            PrimaryText = hit.LeafName,
                            SecondaryText = hit.ParentRelativePath,
                            FullPath = hit.FullPath,
                            TrackCount = hit.TrackCount,
                            RowIndex = i,
                            RootGroupIndex = hit.RootGroupIndex,
                            IsSelected = PathsEqual(request.SelectedFolderPath, hit.FullPath),
                            IsParentFolder = hit.IsParentFolder
                        });
                    }
                }
            }
            else
            {
                currentSearchHits.Clear();
                var trail = SubfolderTreeBuilder.GetBreadcrumbTrail(request.RootNode, currentCrumbPath);
                backButton.Visibility = trail.Count > 1 ? ViewStates.Visible : ViewStates.Gone;

                // Rebuild breadcrumb pills
                crumbRow.RemoveAllViews();
                for (int i = 0; i < trail.Count; i++)
                {
                    var node = trail[i];
                    bool isLast = i == trail.Count - 1;
                    if (i > 0)
                    {
                        var sep = new TextView(ctx)
                        {
                            Text = "›",
                            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                        };
                        sep.SetTextSize(ComplexUnitType.Sp, 14);
                        sep.SetTextColor(palette.OnSurfaceVariant);
                        sep.SetPadding(Dp(ctx, 4), 0, Dp(ctx, 4), 0);
                        crumbRow.AddView(sep);
                    }

                    var chip = new TextView(ctx)
                    {
                        Text = string.IsNullOrWhiteSpace(node.FullPath) ? "All" : node.Name,
                        Ellipsize = TextUtils.TruncateAt.End,
                        Clickable = true,
                        Focusable = true,
                        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                    };
                    chip.SetMaxWidth(Dp(ctx, 160));
                    chip.SetSingleLine(true);
                    chip.SetTextSize(ComplexUnitType.Sp, 12.5f);
                    chip.SetTypeface(Typeface.Create(isLast ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal), TypefaceStyle.Normal);
                    chip.SetPadding(Dp(ctx, 10), Dp(ctx, 5), Dp(ctx, 10), Dp(ctx, 5));

                    var chipBg = new GradientDrawable();
                    chipBg.SetShape(ShapeType.Rectangle);
                    chipBg.SetCornerRadius(Dp(ctx, 14));
                    chipBg.SetColor(isLast ? palette.PrimaryContainer.ToArgb() : AColor.Transparent.ToArgb());
                    chip.Background = chipBg;
                    chip.SetTextColor(isLast ? palette.OnPrimaryContainer : palette.OnSurfaceVariant);
                    chip.Foreground = ResolveSelectableRipple(ctx);

                    var capturedPath = node.FullPath;
                    chip.Click += (_, _) =>
                    {
                        currentCrumbPath = capturedPath;
                        refreshState?.Invoke();
                        recycler.ScrollToPosition(0);
                    };
                    crumbRow.AddView(chip);
                }

                crumbScroll.Post(() => crumbScroll.FullScroll(FocusSearchDirection.Right));

                var currentNode = trail[^1];
                bool isAtRoot = string.IsNullOrWhiteSpace(currentNode.FullPath);
                bool actionSelected = isAtRoot
                    ? string.IsNullOrWhiteSpace(request.SelectedFolderPath)
                    : PathsEqual(request.SelectedFolderPath, currentNode.FullPath);

                entries.Add(new ListRowEntry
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
                    entries.Add(new ListRowEntry
                    {
                        Kind = child.HasChildren ? RowKind.ParentFolder : RowKind.LeafFolder,
                        PrimaryText = child.Name,
                        FullPath = child.FullPath,
                        TrackCount = child.TotalTrackCount,
                        RowIndex = i,
                        RootGroupIndex = child.RootGroupIndex,
                        IsSelected = PathsEqual(request.SelectedFolderPath, child.FullPath),
                        IsParentFolder = child.HasChildren
                    });
                }
            }

            adapter.NotifyDataSetChanged();
        };

        backButton.Click += (_, _) =>
        {
            var trail = SubfolderTreeBuilder.GetBreadcrumbTrail(request.RootNode, currentCrumbPath);
            if (trail.Count > 1)
            {
                currentCrumbPath = trail[^2].FullPath;
                refreshState();
                recycler.ScrollToPosition(0);
            }
        };

        clearSearchBtn.Click += (_, _) =>
        {
            searchInput.Text = string.Empty;
        };

        searchInput.TextChanged += (_, _) =>
        {
            searchQuery = searchInput.Text ?? string.Empty;
            refreshState();
        };

        searchInput.EditorAction += (_, args) =>
        {
            if (args.ActionId == ImeAction.Search && currentSearchHits.Count > 0)
            {
                var first = currentSearchHits[0];
                Complete(new SubfolderPickerResult
                {
                    Cancelled = false,
                    IsAllSubfolders = false,
                    SelectedFolderPath = first.FullPath,
                    SelectedDisplayName = first.LeafName
                });
                args.Handled = true;
            }
        };

        // Hardware/gesture Back inside dialog: clear search -> step up breadcrumb -> dismiss
        dialog.SetOnKeyListener(new BackKeyListener(() =>
        {
            if (!string.IsNullOrEmpty(searchQuery))
            {
                searchInput.Text = string.Empty;
                return true;
            }
            var trail = SubfolderTreeBuilder.GetBreadcrumbTrail(request.RootNode, currentCrumbPath);
            if (trail.Count > 1)
            {
                currentCrumbPath = trail[^2].FullPath;
                refreshState();
                recycler.ScrollToPosition(0);
                return true;
            }
            return false;
        }));

        refreshState();

        dialog.SetContentView(root);
        dialog.SetCancelable(true);
        dialog.SetCanceledOnTouchOutside(true);
        dialog.DismissEvent += (_, _) => tcs.TrySetResult(new SubfolderPickerResult { Cancelled = true });
        dialog.ShowEvent += (_, _) =>
        {
            try
            {
                if (dialog.Behavior != null)
                {
                    dialog.Behavior.SkipCollapsed = true;
                    dialog.Behavior.State = BottomSheetBehavior.StateExpanded;
                }
            }
            catch
            {
                // Ignore behavior timing issues.
            }
        };

        if (ct.CanBeCanceled)
        {
            var reg = ct.Register(() => MainThread.BeginInvokeOnMainThread(() => Complete(new SubfolderPickerResult { Cancelled = true })));
            tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
        }

        dialog.Show();
        return tcs.Task;
    }

    private sealed class BackKeyListener(Func<bool> onBackUp) : Java.Lang.Object, IDialogInterfaceOnKeyListener
    {
        public bool OnKey(IDialogInterface? dialog, Keycode keyCode, KeyEvent? e)
        {
            if (keyCode == Keycode.Back && e?.Action == KeyEventActions.Up)
                return onBackUp();
            return false;
        }
    }

    private sealed class MaxHeightFrameLayout : FrameLayout
    {
        private readonly int _maxHeightPx;

        public MaxHeightFrameLayout(Context context, int maxHeightPx) : base(context)
        {
            _maxHeightPx = maxHeightPx;
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            var mode = AView.MeasureSpec.GetMode(heightMeasureSpec);
            var size = AView.MeasureSpec.GetSize(heightMeasureSpec);

            if (mode == MeasureSpecMode.Unspecified || size > _maxHeightPx)
            {
                heightMeasureSpec = AView.MeasureSpec.MakeMeasureSpec(_maxHeightPx, MeasureSpecMode.AtMost);
            }

            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }
    }

    private sealed class SubfolderAdapter : RecyclerView.Adapter
    {
        private const int ViewTypeRow = 0;
        private const int ViewTypeEmpty = 1;

        private readonly Context _context;
        private readonly M3Palette _palette;
        private readonly List<ListRowEntry> _entries;
        private readonly Func<string> _getQuery;
        private readonly Action<ListRowEntry> _onClick;

        public SubfolderAdapter(
            Context context,
            M3Palette palette,
            List<ListRowEntry> entries,
            Func<string> getQuery,
            Action<ListRowEntry> onClick)
        {
            _context = context;
            _palette = palette;
            _entries = entries;
            _getQuery = getQuery;
            _onClick = onClick;
        }

        public override int ItemCount => _entries.Count;

        public override int GetItemViewType(int position)
            => _entries[position].Kind == RowKind.EmptyState ? ViewTypeEmpty : ViewTypeRow;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            if (viewType == ViewTypeEmpty)
            {
                var emptyText = new TextView(_context)
                {
                    Gravity = GravityFlags.Center,
                    LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                };
                emptyText.SetTextSize(ComplexUnitType.Sp, 14);
                emptyText.SetTextColor(_palette.OnSurfaceVariant);
                emptyText.SetPadding(Dp(_context, 24), Dp(_context, 32), Dp(_context, 24), Dp(_context, 32));
                return new EmptyViewHolder(emptyText);
            }

            var wrapper = new LinearLayout(_context)
            {
                Orientation = AOrientation.Vertical,
                LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };

            var row = new LinearLayout(_context)
            {
                Orientation = AOrientation.Horizontal,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent),
                Clickable = true,
                Focusable = true
            };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(Dp(_context, 16), Dp(_context, 8), Dp(_context, 16), Dp(_context, 8));
            row.Foreground = ResolveSelectableRipple(_context);

            var icon = new ImageView(_context)
            {
                LayoutParameters = new LinearLayout.LayoutParams(Dp(_context, 22), Dp(_context, 22))
                {
                    RightMargin = Dp(_context, 14)
                }
            };
            row.AddView(icon);

            var textCol = new LinearLayout(_context)
            {
                Orientation = AOrientation.Vertical,
                LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
            };

            var primary = new TextView(_context)
            {
                Ellipsize = TextUtils.TruncateAt.End,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };
            primary.SetSingleLine(true);
            primary.SetTextSize(ComplexUnitType.Sp, 14);
            textCol.AddView(primary);

            var secondary = new TextView(_context)
            {
                Ellipsize = TextUtils.TruncateAt.Start,
                Visibility = ViewStates.Gone,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };
            secondary.SetSingleLine(true);
            secondary.SetTextSize(ComplexUnitType.Sp, 12);
            textCol.AddView(secondary);
            row.AddView(textCol);

            var count = new TextView(_context)
            {
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = Dp(_context, 10)
                }
            };
            count.SetSingleLine(true);
            count.SetTextSize(ComplexUnitType.Sp, 12);
            row.AddView(count);

            var trailingIcon = new ImageView(_context)
            {
                Visibility = ViewStates.Gone,
                LayoutParameters = new LinearLayout.LayoutParams(Dp(_context, 18), Dp(_context, 18))
                {
                    LeftMargin = Dp(_context, 6)
                }
            };
            row.AddView(trailingIcon);

            wrapper.AddView(row);

            var divider = CreateDivider(_context, _palette.OutlineVariant);
            divider.Visibility = ViewStates.Gone;
            wrapper.AddView(divider);

            return new RowViewHolder(wrapper, row, icon, primary, secondary, count, trailingIcon, divider);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var entry = _entries[position];
            if (holder is EmptyViewHolder evh)
            {
                evh.Text.Text = entry.PrimaryText;
                return;
            }

            if (holder is not RowViewHolder rvh)
                return;

            var query = _getQuery().Trim();

            rvh.Row.SetMinimumHeight(Dp(_context, entry.Kind == RowKind.SearchHit ? 56 : 52));

            // Zebra + Semantic native Material 3 surface roles
            AColor rowBg;
            if (entry.IsSelected)
            {
                rowBg = _palette.PrimaryContainer;
            }
            else
            {
                rowBg = entry.Kind switch
                {
                    RowKind.ActionAllIn => _palette.ActionRowBg,
                    RowKind.ParentFolder => entry.RowIndex % 2 == 1 ? _palette.ParentRowBg : _palette.SurfaceContainer,
                    RowKind.LeafFolder => entry.RowIndex % 2 == 1 ? _palette.SurfaceContainer : AColor.Transparent,
                    RowKind.SearchHit => _palette.GroupTints[Math.Abs(entry.RootGroupIndex) % _palette.GroupTints.Length],
                    _ => AColor.Transparent
                };
            }
            rvh.Row.SetBackgroundColor(rowBg);

            var primaryTextColor = entry.IsSelected ? _palette.OnPrimaryContainer : _palette.OnSurface;
            var secondaryTextColor = entry.IsSelected ? _palette.OnPrimaryContainer : _palette.OnSurfaceVariant;

            var iconRes = entry.Kind switch
            {
                RowKind.ActionAllIn => Resource.Drawable.ic_subfolder_library,
                RowKind.ParentFolder => Resource.Drawable.ic_subfolder_open,
                RowKind.SearchHit => entry.IsParentFolder ? Resource.Drawable.ic_subfolder_open : Resource.Drawable.ic_subfolder_folder,
                _ => Resource.Drawable.ic_subfolder_folder
            };
            var iconColor = entry.IsSelected
                ? _palette.OnPrimaryContainer
                : (entry.Kind == RowKind.ActionAllIn ? _palette.Primary : _palette.OnSurfaceVariant);

            var iconDrawable = ContextCompat.GetDrawable(_context, iconRes)?.Mutate();
            if (iconDrawable != null)
            {
                iconDrawable.SetTint(iconColor.ToArgb());
                rvh.Icon.SetImageDrawable(iconDrawable);
            }

            if (entry.Kind == RowKind.SearchHit && !string.IsNullOrEmpty(query))
            {
                rvh.Primary.SetText(BuildHighlightedText(entry.PrimaryText, query, _palette.Primary), TextView.BufferType.Spannable);
            }
            else
            {
                rvh.Primary.Text = entry.PrimaryText;
            }
            rvh.Primary.SetTextColor(primaryTextColor);
            rvh.Primary.SetTypeface(
                Typeface.Create(entry.Kind is RowKind.ActionAllIn or RowKind.ParentFolder || entry.IsSelected ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal),
                TypefaceStyle.Normal);

            if (!string.IsNullOrWhiteSpace(entry.SecondaryText))
            {
                rvh.Secondary.Visibility = ViewStates.Visible;
                rvh.Secondary.Text = entry.SecondaryText;
                rvh.Secondary.SetTextColor(secondaryTextColor);
            }
            else
            {
                rvh.Secondary.Visibility = ViewStates.Gone;
                rvh.Secondary.Text = string.Empty;
            }

            rvh.Count.Text = entry.TrackCount.ToString();
            rvh.Count.SetTextColor(entry.Kind == RowKind.ActionAllIn && !entry.IsSelected
                ? _palette.Primary
                : secondaryTextColor);

            if (entry.Kind == RowKind.ParentFolder)
            {
                rvh.TrailingIcon.Visibility = ViewStates.Visible;
                var chev = ContextCompat.GetDrawable(_context, Resource.Drawable.ic_subfolder_chevron)?.Mutate();
                if (chev != null)
                {
                    chev.SetTint(secondaryTextColor.ToArgb());
                    rvh.TrailingIcon.SetImageDrawable(chev);
                }
            }
            else if (entry.IsSelected)
            {
                rvh.TrailingIcon.Visibility = ViewStates.Visible;
                var check = ContextCompat.GetDrawable(_context, Resource.Drawable.ic_subfolder_check)?.Mutate();
                if (check != null)
                {
                    check.SetTint(_palette.OnPrimaryContainer.ToArgb());
                    rvh.TrailingIcon.SetImageDrawable(check);
                }
            }
            else
            {
                rvh.TrailingIcon.Visibility = ViewStates.Gone;
            }

            rvh.Divider.Visibility = entry.Kind == RowKind.ActionAllIn ? ViewStates.Visible : ViewStates.Gone;
            rvh.Row.SetOnClickListener(new ClickListener(() => _onClick(entry)));
        }

        private static ICharSequence BuildHighlightedText(string text, string query, AColor highlightColor)
        {
            var span = new SpannableString(text);
            var idx = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                span.SetSpan(new ForegroundColorSpan(highlightColor), idx, idx + query.Length, SpanTypes.ExclusiveExclusive);
                span.SetSpan(new StyleSpan(TypefaceStyle.Bold), idx, idx + query.Length, SpanTypes.ExclusiveExclusive);
            }
            return span;
        }
    }

    private sealed class EmptyViewHolder(TextView text) : RecyclerView.ViewHolder(text)
    {
        public TextView Text { get; } = text;
    }

    private sealed class RowViewHolder(
        LinearLayout wrapper,
        LinearLayout row,
        ImageView icon,
        TextView primary,
        TextView secondary,
        TextView count,
        ImageView trailingIcon,
        AView divider) : RecyclerView.ViewHolder(wrapper)
    {
        public LinearLayout Row { get; } = row;
        public ImageView Icon { get; } = icon;
        public TextView Primary { get; } = primary;
        public TextView Secondary { get; } = secondary;
        public TextView Count { get; } = count;
        public ImageView TrailingIcon { get; } = trailingIcon;
        public AView Divider { get; } = divider;
    }

    private sealed class ClickListener(Action onClick) : Java.Lang.Object, AView.IOnClickListener
    {
        public void OnClick(AView? v) => onClick();
    }

    private static bool PathsEqual(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        var normA = a.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        var normB = b.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
    }

    private static Drawable? ResolveSelectableRipple(Context ctx)
    {
        var typedValue = new TypedValue();
        if (ctx.Theme?.ResolveAttribute(global::Android.Resource.Attribute.SelectableItemBackground, typedValue, true) == true &&
            typedValue.ResourceId != 0)
        {
            return ContextCompat.GetDrawable(ctx, typedValue.ResourceId);
        }
        return null;
    }

    private static Drawable? ResolveBorderlessRipple(Context ctx)
    {
        var typedValue = new TypedValue();
        if (ctx.Theme?.ResolveAttribute(global::Android.Resource.Attribute.SelectableItemBackgroundBorderless, typedValue, true) == true &&
            typedValue.ResourceId != 0)
        {
            return ContextCompat.GetDrawable(ctx, typedValue.ResourceId);
        }
        return ResolveSelectableRipple(ctx);
    }

    private static AView CreateDivider(Context ctx, AColor color)
    {
        return new MaterialDivider(ctx)
        {
            DividerColor = color.ToArgb(),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(ctx, 1))
        };
    }

    private static int Dp(Context ctx, float dp)
    {
        var density = ctx.Resources?.DisplayMetrics?.Density ?? 1f;
        return (int)Math.Round(dp * density);
    }
}
