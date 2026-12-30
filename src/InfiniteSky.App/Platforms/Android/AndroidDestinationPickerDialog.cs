using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.Core.Content;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Color;
using Google.Android.Material.Divider;
using Google.Android.Material.RadioButton;
using InfiniteSky.Core.Interfaces;
using Java.Lang;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;
using AOrientation = Android.Widget.Orientation;
using Math = System.Math;

namespace InfiniteSky.App.Platforms.Android;

internal static class AndroidDestinationPickerDialog
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    private abstract class PickerEntry;

    private sealed class HeaderEntry(string displayHeader, int count) : PickerEntry
    {
        public string DisplayHeader { get; } = displayHeader;
        public int Count { get; } = count;
    }

    private sealed class FolderEntry(DestinationPickerItem item) : PickerEntry
    {
        public DestinationPickerItem Item { get; } = item;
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

        public static M3Palette Resolve(Context context, bool isDark)
        {
            AColor Get(int attr, int lightFallback, int darkFallback)
            {
                var fallback = isDark ? darkFallback : lightFallback;
                return new AColor(MaterialColors.GetColor(context, attr, fallback));
            }

            return new M3Palette
            {
                SurfaceContainerLow = Get(Resource.Attribute.colorSurfaceContainerLow, unchecked((int)0xFFF7F2FA), unchecked((int)0xFF211F26)),
                SurfaceContainer = Get(Resource.Attribute.colorSurfaceContainer, unchecked((int)0xFFF3EDF7), unchecked((int)0xFF28262E)),
                SurfaceContainerHigh = Get(Resource.Attribute.colorSurfaceContainerHigh, unchecked((int)0xFFECE6F0), unchecked((int)0xFF2B2930)),
                Primary = Get(Resource.Attribute.colorPrimary, unchecked((int)0xFF0B57D0), unchecked((int)0xFFA8C7FA)),
                PrimaryContainer = Get(Resource.Attribute.colorPrimaryContainer, unchecked((int)0xFFD3E3FD), unchecked((int)0xFF0842A0)),
                OnPrimaryContainer = Get(Resource.Attribute.colorOnPrimaryContainer, unchecked((int)0xFF041E49), unchecked((int)0xFFD3E3FD)),
                OnSurface = Get(Resource.Attribute.colorOnSurface, unchecked((int)0xFF1D1B20), unchecked((int)0xFFE6E0E9)),
                OnSurfaceVariant = Get(Resource.Attribute.colorOnSurfaceVariant, unchecked((int)0xFF49454F), unchecked((int)0xFFCAC4D0)),
                OutlineVariant = Get(Resource.Attribute.colorOutlineVariant, unchecked((int)0xFFCAC4D0), unchecked((int)0xFF49454F))
            };
        }
    }

    public static async Task<DestinationPickerResult?> ShowAsync(DestinationPickerRequest request, CancellationToken ct = default)
    {
        if (!await DialogGate.WaitAsync(0, ct).ConfigureAwait(false))
            return new DestinationPickerResult { Cancelled = true };

        try
        {
            return await MainThread.InvokeOnMainThreadAsync(() => ShowInternalAsync(request, ct));
        }
        finally
        {
            DialogGate.Release();
        }
    }

    private static Task<DestinationPickerResult?> ShowInternalAsync(DestinationPickerRequest request, CancellationToken ct)
    {
        var activity = Platform.CurrentActivity;
        if (activity == null || activity.IsFinishing || activity.IsDestroyed)
            return Task.FromResult<DestinationPickerResult?>(null);

        var isDark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
        var themeResId = isDark
            ? Resource.Style.Theme_Material3_Dark_BottomSheetDialog
            : Resource.Style.Theme_Material3_Light_BottomSheetDialog;

        var dialog = new BottomSheetDialog(activity, themeResId);
        var ctx = dialog.Context;
        var palette = M3Palette.Resolve(ctx, isDark);
        var tcs = new TaskCompletionSource<DestinationPickerResult?>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Complete(DestinationPickerResult result)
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

        // Root sheet vertical container (keep background transparent so M3 BottomSheetDialog's 28dp rounded top corners show)
        var root = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Vertical,
            LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };

        // Native Material 3 drag handle
        var dragHandle = new BottomSheetDragHandleView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        root.AddView(dragHandle);

        // Header row: Title + group/folder counts
        var headerRow = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        headerRow.SetGravity(GravityFlags.CenterVertical);
        headerRow.SetPadding(Dp(ctx, 20), Dp(ctx, 2), Dp(ctx, 20), Dp(ctx, 12));

        var titleView = new TextView(ctx)
        {
            Text = request.Title,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        titleView.SetTextSize(ComplexUnitType.Sp, 18);
        titleView.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        titleView.SetTextColor(palette.OnSurface);
        headerRow.AddView(titleView);

        var groupWord = request.Groups.Count == 1 ? "group" : "groups";
        var folderWord = request.TotalFolderCount == 1 ? "folder" : "folders";
        var countView = new TextView(ctx)
        {
            Text = $"{request.Groups.Count} {groupWord} · {request.TotalFolderCount} {folderWord}",
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        };
        countView.SetTextSize(ComplexUnitType.Sp, 12);
        countView.SetTextColor(palette.OnSurfaceVariant);
        headerRow.AddView(countView);
        root.AddView(headerRow);

        // Divider above pinned In-place row
        root.AddView(CreateDivider(ctx, palette.OutlineVariant));

        // Pinned In-place row
        var inPlaceView = CreateFolderRowView(ctx, palette, compact: true);
        BindFolderRow(ctx, palette, inPlaceView, request.InPlaceItem, isAlt: false);
        inPlaceView.Click += (_, _) => Complete(new DestinationPickerResult
        {
            Cancelled = false,
            IsInPlace = true
        });
        root.AddView(inPlaceView);

        // Divider below pinned In-place row
        root.AddView(CreateDivider(ctx, palette.OutlineVariant));

        // Grouped scrollable list
        if (request.Groups.Count == 0)
        {
            var emptyView = new TextView(ctx)
            {
                Text = "No destination folders configured in Settings.",
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };
            emptyView.SetTextSize(ComplexUnitType.Sp, 13);
            emptyView.SetTextColor(palette.OnSurfaceVariant);
            emptyView.SetPadding(Dp(ctx, 20), Dp(ctx, 20), Dp(ctx, 20), Dp(ctx, 28));
            root.AddView(emptyView);
        }
        else
        {
            var entries = new List<PickerEntry>();
            foreach (var group in request.Groups)
            {
                entries.Add(new HeaderEntry(group.DisplayHeader, group.Items.Count));
                foreach (var item in group.Items)
                {
                    entries.Add(new FolderEntry(item));
                }
            }

            var displayMetrics = ctx.Resources?.DisplayMetrics;
            var screenHeightPx = displayMetrics?.HeightPixels ?? Dp(ctx, 720);
            var maxListHeightPx = (int)(screenHeightPx * 0.60);

            var recycler = new RecyclerView(ctx)
            {
                NestedScrollingEnabled = true,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };
            recycler.SetLayoutManager(new LinearLayoutManager(ctx));
            recycler.SetClipToPadding(false);
            recycler.SetPadding(0, 0, 0, Dp(ctx, 16));

            var adapter = new DestinationGroupAdapter(ctx, palette, entries, item =>
            {
                if (!item.CanWrite)
                    return;
                Complete(new DestinationPickerResult
                {
                    Cancelled = false,
                    IsInPlace = false,
                    SelectedDestinationId = item.Id
                });
            });
            recycler.SetAdapter(adapter);
            recycler.AddItemDecoration(new StickyHeaderItemDecoration(ctx, palette, adapter));

            // Wrap RecyclerView in a max-height FrameLayout so header + In-place remain pinned
            var listContainer = new MaxHeightFrameLayout(ctx, maxListHeightPx)
            {
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            };
            listContainer.AddView(recycler, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            root.AddView(listContainer);

            // Scroll currently selected destination into view
            var selectedIdx = entries.FindIndex(e => e is FolderEntry fe && fe.Item.IsSelected);
            if (selectedIdx >= 0)
            {
                recycler.Post(() =>
                {
                    try
                    {
                        recycler.ScrollToPosition(Math.Max(0, selectedIdx - 1));
                    }
                    catch
                    {
                        // Ignore layout timing errors.
                    }
                });
            }
        }

        dialog.SetContentView(root);
        dialog.SetCancelable(true);
        dialog.SetCanceledOnTouchOutside(true);
        dialog.DismissEvent += (_, _) => tcs.TrySetResult(new DestinationPickerResult { Cancelled = true });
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
            var reg = ct.Register(() => MainThread.BeginInvokeOnMainThread(() => Complete(new DestinationPickerResult { Cancelled = true })));
            tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
        }

        dialog.Show();
        return tcs.Task;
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

    private sealed class HeaderViewHolder : RecyclerView.ViewHolder
    {
        public TextView PathText { get; }
        public TextView CountText { get; }

        public HeaderViewHolder(AView itemView, TextView pathText, TextView countText) : base(itemView)
        {
            PathText = pathText;
            CountText = countText;
        }
    }

    private sealed class FolderRowRefs
    {
        public required LinearLayout Root { get; init; }
        public required MaterialRadioButton Radio { get; init; }
        public required ImageView LockIcon { get; init; }
        public required TextView LabelText { get; init; }
        public required TextView SuggestedBadge { get; init; }
        public required TextView SubtitleText { get; init; }
    }

    private sealed class FolderViewHolder : RecyclerView.ViewHolder
    {
        public FolderRowRefs Refs { get; }

        public FolderViewHolder(FolderRowRefs refs) : base(refs.Root)
        {
            Refs = refs;
        }
    }

    private sealed class DestinationGroupAdapter : RecyclerView.Adapter
    {
        public const int ViewTypeHeader = 0;
        public const int ViewTypeFolder = 1;

        private readonly Context _context;
        private readonly M3Palette _palette;
        private readonly IReadOnlyList<PickerEntry> _entries;
        private readonly Action<DestinationPickerItem> _onSelect;

        public DestinationGroupAdapter(
            Context context,
            M3Palette palette,
            IReadOnlyList<PickerEntry> entries,
            Action<DestinationPickerItem> onSelect)
        {
            _context = context;
            _palette = palette;
            _entries = entries;
            _onSelect = onSelect;
        }

        public override int ItemCount => _entries.Count;

        public override int GetItemViewType(int position)
            => _entries[position] is HeaderEntry ? ViewTypeHeader : ViewTypeFolder;

        public bool IsHeader(int position)
            => position >= 0 && position < _entries.Count && _entries[position] is HeaderEntry;

        public int GetHeaderPositionForItem(int itemPosition)
        {
            for (var i = Math.Min(itemPosition, _entries.Count - 1); i >= 0; i--)
            {
                if (_entries[i] is HeaderEntry)
                    return i;
            }
            return -1;
        }

        public HeaderEntry? GetHeaderEntry(int position)
            => position >= 0 && position < _entries.Count ? _entries[position] as HeaderEntry : null;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            if (viewType == ViewTypeHeader)
            {
                var (view, pathText, countText) = CreateHeaderView(_context, _palette);
                return new HeaderViewHolder(view, pathText, countText);
            }

            var rowRefs = CreateFolderRowView(_context, _palette, compact: true);
            return new FolderViewHolder(new FolderRowRefs
            {
                Root = rowRefs,
                Radio = (MaterialRadioButton)rowRefs.FindViewWithTag("radio")!,
                LockIcon = (ImageView)rowRefs.FindViewWithTag("lock")!,
                LabelText = (TextView)rowRefs.FindViewWithTag("label")!,
                SuggestedBadge = (TextView)rowRefs.FindViewWithTag("badge")!,
                SubtitleText = (TextView)rowRefs.FindViewWithTag("subtitle")!
            });
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var entry = _entries[position];
            if (holder is HeaderViewHolder hvh && entry is HeaderEntry he)
            {
                hvh.PathText.Text = he.DisplayHeader;
                hvh.CountText.Text = he.Count.ToString();
                return;
            }

            if (holder is FolderViewHolder fvh && entry is FolderEntry fe)
            {
                var item = fe.Item;
                var isAlt = item.IndexInGroup % 2 == 1;
                BindFolderRow(_context, _palette, fvh.Refs.Root, item, isAlt);
                if (item.CanWrite)
                {
                    fvh.Refs.Root.SetOnClickListener(new ClickListener(() => _onSelect(item)));
                }
                else
                {
                    fvh.Refs.Root.SetOnClickListener(null);
                    fvh.Refs.Root.Clickable = false;
                }
            }
        }
    }

    private sealed class ClickListener(Action onClick) : Java.Lang.Object, AView.IOnClickListener
    {
        public void OnClick(AView? v) => onClick();
    }

    private sealed class StickyHeaderItemDecoration : RecyclerView.ItemDecoration
    {
        private readonly DestinationGroupAdapter _adapter;
        private readonly AView _headerView;
        private readonly TextView _pathText;
        private readonly TextView _countText;
        private int _headerHeight;

        public StickyHeaderItemDecoration(Context context, M3Palette palette, DestinationGroupAdapter adapter)
        {
            _adapter = adapter;
            (_headerView, _pathText, _countText) = CreateHeaderView(context, palette);
        }

        public override void OnDrawOver(Canvas c, RecyclerView parent, RecyclerView.State state)
        {
            base.OnDrawOver(c, parent, state);

            var topChild = parent.GetChildAt(0);
            if (topChild == null)
                return;

            var topChildPosition = parent.GetChildAdapterPosition(topChild);
            if (topChildPosition == RecyclerView.NoPosition)
                return;

            var headerPos = _adapter.GetHeaderPositionForItem(topChildPosition);
            if (headerPos < 0)
                return;

            var headerEntry = _adapter.GetHeaderEntry(headerPos);
            if (headerEntry == null)
                return;

            _pathText.Text = headerEntry.DisplayHeader;
            _countText.Text = headerEntry.Count.ToString();
            FixLayoutSize(parent, _headerView);

            var contactPoint = _headerHeight;
            var childInContact = GetChildInContact(parent, contactPoint, headerPos);
            if (childInContact != null)
            {
                var childPos = parent.GetChildAdapterPosition(childInContact);
                if (childPos != RecyclerView.NoPosition && _adapter.IsHeader(childPos))
                {
                    c.Save();
                    c.Translate(0, childInContact.Top - _headerHeight);
                    _headerView.Draw(c);
                    c.Restore();
                    return;
                }
            }

            c.Save();
            c.Translate(0, 0);
            _headerView.Draw(c);
            c.Restore();
        }

        private AView? GetChildInContact(RecyclerView parent, int contactPoint, int currentHeaderPos)
        {
            for (var i = 0; i < parent.ChildCount; i++)
            {
                var child = parent.GetChildAt(i);
                if (child == null) continue;

                var pos = parent.GetChildAdapterPosition(child);
                if (pos == currentHeaderPos) continue;

                if (child.Bottom > contactPoint && child.Top <= contactPoint)
                    return child;
            }
            return null;
        }

        private void FixLayoutSize(ViewGroup parent, AView view)
        {
            var widthSpec = AView.MeasureSpec.MakeMeasureSpec(parent.Width, MeasureSpecMode.Exactly);
            var heightSpec = AView.MeasureSpec.MakeMeasureSpec(parent.Height, MeasureSpecMode.Unspecified);

            var childWidthSpec = ViewGroup.GetChildMeasureSpec(widthSpec, parent.PaddingLeft + parent.PaddingRight, view.LayoutParameters?.Width ?? ViewGroup.LayoutParams.MatchParent);
            var childHeightSpec = ViewGroup.GetChildMeasureSpec(heightSpec, 0, view.LayoutParameters?.Height ?? ViewGroup.LayoutParams.WrapContent);

            view.Measure(childWidthSpec, childHeightSpec);
            _headerHeight = view.MeasuredHeight;
            view.Layout(0, 0, view.MeasuredWidth, view.MeasuredHeight);
        }
    }

    private static (AView View, TextView PathText, TextView CountText) CreateHeaderView(Context ctx, M3Palette palette)
    {
        var container = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Vertical,
            LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        container.SetBackgroundColor(palette.SurfaceContainerHigh);

        var row = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(ctx, 16), Dp(ctx, 8), Dp(ctx, 16), Dp(ctx, 8));

        var pathText = new TextView(ctx)
        {
            Ellipsize = TextUtils.TruncateAt.Start,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        pathText.SetSingleLine(true);
        pathText.SetTextSize(ComplexUnitType.Sp, 12);
        pathText.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        pathText.SetTextColor(palette.OnSurfaceVariant);
        row.AddView(pathText);

        var countText = new TextView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        };
        countText.SetSingleLine(true);
        countText.SetTextSize(ComplexUnitType.Sp, 12);
        countText.SetTextColor(palette.OnSurfaceVariant);
        countText.SetPadding(Dp(ctx, 10), 0, 0, 0);
        row.AddView(countText);

        container.AddView(row);
        container.AddView(CreateDivider(ctx, palette.OutlineVariant));
        return (container, pathText, countText);
    }

    private static LinearLayout CreateFolderRowView(Context ctx, M3Palette palette, bool compact)
    {
        var root = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        root.SetGravity(GravityFlags.CenterVertical);
        root.SetMinimumHeight(Dp(ctx, compact ? 48 : 56));
        root.SetPadding(Dp(ctx, 16), Dp(ctx, compact ? 8 : 11), Dp(ctx, 16), Dp(ctx, compact ? 8 : 11));

        // Leading radio button (writable) OR lock icon (read-only)
        var leadingSlot = new FrameLayout(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 32), Dp(ctx, 32))
            {
                RightMargin = Dp(ctx, 10)
            }
        };

        var radio = new MaterialRadioButton(ctx)
        {
            Tag = "radio",
            Clickable = false,
            Focusable = false,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center)
        };
        radio.SetMinWidth(0);
        radio.SetMinimumWidth(0);
        radio.SetMinHeight(0);
        radio.SetMinimumHeight(0);
        radio.SetPadding(0, 0, 0, 0);
        radio.ButtonTintList = new ColorStateList(
            new[]
            {
                new[] { global::Android.Resource.Attribute.StateChecked },
                new[] { -global::Android.Resource.Attribute.StateChecked }
            },
            new[]
            {
                palette.Primary.ToArgb(),
                palette.OnSurfaceVariant.ToArgb()
            });
        leadingSlot.AddView(radio);

        var lockIcon = new ImageView(ctx)
        {
            Tag = "lock",
            Visibility = ViewStates.Gone,
            LayoutParameters = new FrameLayout.LayoutParams(Dp(ctx, 20), Dp(ctx, 20), GravityFlags.Center)
        };
        var lockDrawable = ContextCompat.GetDrawable(ctx, Resource.Drawable.ic_destination_lock)?.Mutate();
        if (lockDrawable != null)
        {
            lockDrawable.SetTint(palette.OnSurfaceVariant.ToArgb());
            lockIcon.SetImageDrawable(lockDrawable);
        }
        leadingSlot.AddView(lockIcon);
        root.AddView(leadingSlot);

        // Text stack
        var textCol = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Vertical,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };

        var titleRow = new LinearLayout(ctx)
        {
            Orientation = AOrientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        titleRow.SetGravity(GravityFlags.CenterVertical);

        var label = new TextView(ctx)
        {
            Tag = "label",
            Ellipsize = TextUtils.TruncateAt.End,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        label.SetSingleLine(true);
        label.SetTextSize(ComplexUnitType.Sp, 14);
        titleRow.AddView(label);

        var badgeBg = new GradientDrawable();
        badgeBg.SetShape(ShapeType.Rectangle);
        badgeBg.SetCornerRadius(Dp(ctx, 12));
        badgeBg.SetColor(palette.PrimaryContainer.ToArgb());

        var badge = new TextView(ctx)
        {
            Tag = "badge",
            Text = "Suggested",
            Background = badgeBg,
            Visibility = ViewStates.Gone,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = Dp(ctx, 8)
            }
        };
        badge.SetTextSize(ComplexUnitType.Sp, 11);
        badge.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        badge.SetTextColor(palette.OnPrimaryContainer);
        badge.SetPadding(Dp(ctx, 8), Dp(ctx, 2), Dp(ctx, 8), Dp(ctx, 2));
        titleRow.AddView(badge);

        textCol.AddView(titleRow);

        var subtitle = new TextView(ctx)
        {
            Tag = "subtitle",
            Ellipsize = TextUtils.TruncateAt.Start,
            Visibility = ViewStates.Gone,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        subtitle.SetSingleLine(true);
        subtitle.SetTextSize(ComplexUnitType.Sp, 12);
        textCol.AddView(subtitle);

        root.AddView(textCol);
        return root;
    }

    private static void BindFolderRow(Context ctx, M3Palette palette, LinearLayout root, DestinationPickerItem item, bool isAlt)
    {
        var radio = (MaterialRadioButton)root.FindViewWithTag("radio")!;
        var lockIcon = (ImageView)root.FindViewWithTag("lock")!;
        var label = (TextView)root.FindViewWithTag("label")!;
        var badge = (TextView)root.FindViewWithTag("badge")!;
        var subtitle = (TextView)root.FindViewWithTag("subtitle")!;

        label.Text = item.Label;
        label.SetTypeface(
            Typeface.Create(item.IsSelected ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal),
            TypefaceStyle.Normal);

        badge.Visibility = item.IsSuggested ? ViewStates.Visible : ViewStates.Gone;

        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            subtitle.Text = item.Subtitle;
            subtitle.Visibility = ViewStates.Visible;
        }
        else
        {
            subtitle.Text = string.Empty;
            subtitle.Visibility = ViewStates.Gone;
        }

        if (!item.CanWrite)
        {
            radio.Visibility = ViewStates.Gone;
            lockIcon.Visibility = ViewStates.Visible;
            root.Clickable = false;
            root.Enabled = false;
            root.Alpha = 0.58f;
            root.Foreground = null;
            root.SetBackgroundColor(isAlt ? palette.SurfaceContainer : AColor.Transparent);
            label.SetTextColor(palette.OnSurfaceVariant);
            subtitle.SetTextColor(palette.OnSurfaceVariant);
            return;
        }

        radio.Visibility = ViewStates.Visible;
        radio.Checked = item.IsSelected;
        lockIcon.Visibility = ViewStates.Gone;
        root.Clickable = true;
        root.Enabled = true;
        root.Alpha = 1f;
        root.Foreground = ResolveSelectableRipple(ctx);

        if (item.IsSelected)
        {
            root.SetBackgroundColor(palette.PrimaryContainer);
            label.SetTextColor(palette.OnPrimaryContainer);
            subtitle.SetTextColor(palette.OnPrimaryContainer);
        }
        else
        {
            root.SetBackgroundColor(isAlt ? palette.SurfaceContainer : AColor.Transparent);
            label.SetTextColor(palette.OnSurface);
            subtitle.SetTextColor(palette.OnSurfaceVariant);
        }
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

    private static AView CreateDivider(Context ctx, AColor color)
    {
        var divider = new MaterialDivider(ctx)
        {
            DividerColor = color.ToArgb(),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(ctx, 1))
        };
        return divider;
    }

    private static int Dp(Context ctx, float dp)
    {
        var density = ctx.Resources?.DisplayMetrics?.Density ?? 1f;
        return (int)Math.Round(dp * density);
    }
}
