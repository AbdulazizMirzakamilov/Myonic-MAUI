#if ANDROID
using Android.Content;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.Core.View;
using Google.Android.Material.BottomNavigation;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Microsoft.Maui.Controls.Platform.Compatibility;
using Myonic.Services;

namespace Myonic.Platforms.Android;

public class CustomShellRenderer : ShellRenderer
{
    public CustomShellRenderer(Context context) : base(context)
    {
    }

    protected override IShellBottomNavViewAppearanceTracker CreateBottomNavViewAppearanceTracker(ShellItem shellItem)
    {
        return new CustomBottomNavViewAppearanceTracker(this, shellItem);
    }
}

public class CustomBottomNavViewAppearanceTracker : ShellBottomNavViewAppearanceTracker
{
    private BottomNavigationView? _bottomView;
    private readonly IThemeService? _themeService;
    private readonly Action<bool>? _themeChangedHandler;
    private BottomNavInsetsListener? _insetsListener;

    public CustomBottomNavViewAppearanceTracker(IShellContext shellContext, ShellItem shellItem)
        : base(shellContext, shellItem)
    {
        // Listen to dynamic theme changes
        _themeService = IPlatformApplication.Current?.Services.GetService<IThemeService>();
        if (_themeService != null)
        {
            _themeChangedHandler = isDark =>
            {
                var bottomView = _bottomView;
                if (bottomView != null && bottomView.IsAttachedToWindow)
                {
                    bottomView.Post(() =>
                    {
                        if (bottomView.IsAttachedToWindow)
                        {
                            ApplyThemeColors(bottomView, isDark);
                        }
                    });
                }
            };
            _themeService.ThemeChanged += _themeChangedHandler;
        }
    }

    public override void SetAppearance(BottomNavigationView bottomView, IShellAppearanceElement appearance)
    {
        base.SetAppearance(bottomView, appearance);
        _bottomView = bottomView;

        var density = bottomView.Context?.Resources?.DisplayMetrics?.Density ?? 1.0f;

        // 1. Force labeled mode (all icons and titles always visible simultaneously)
        bottomView.LabelVisibilityMode = LabelVisibilityMode.LabelVisibilityLabeled;

        // 2. Consistent typography across all Android OEMs and font engines
        bottomView.ItemTextAppearanceActive = Resource.Style.BottomNavTextActive;
        bottomView.ItemTextAppearanceInactive = Resource.Style.BottomNavTextInactive;

        // 3. Explicit icon size, vertical padding, and compact active pill so icons NEVER collide with labels
        bottomView.ItemIconSize = (int)(22 * density);
        bottomView.ItemPaddingTop = (int)(8 * density);
        bottomView.ItemPaddingBottom = (int)(10 * density);
        bottomView.ItemActiveIndicatorEnabled = true;
        bottomView.ItemActiveIndicatorWidth = (int)(52 * density);
        bottomView.ItemActiveIndicatorHeight = (int)(32 * density);
        bottomView.ItemActiveIndicatorMarginHorizontal = (int)(4 * density);

        // 4. Zero internal padding — system navigation bar inset is applied as bottomMargin instead
        //    so the floating dock keeps identical proportions on gesture-nav, 3-button, and edge-to-edge devices
        bottomView.SetPadding(0, 0, 0, 0);
        bottomView.SetMinimumHeight((int)(68 * density));

        int marginH = (int)(10 * density);
        int baseMarginB = (int)(10 * density);

        if (bottomView.LayoutParameters is ViewGroup.MarginLayoutParams lp)
        {
            lp.Height = ViewGroup.LayoutParams.WrapContent;
            lp.SetMargins(marginH, 0, marginH, baseMarginB);
            bottomView.LayoutParameters = lp;
        }

        _insetsListener ??= new BottomNavInsetsListener(marginH, baseMarginB);
        ViewCompat.SetOnApplyWindowInsetsListener(bottomView, _insetsListener);
        ViewCompat.RequestApplyInsets(bottomView);

        bottomView.Elevation = 14 * density;

        // Reset child subpages when active tab is re-selected
        bottomView.ItemReselected -= OnBottomViewItemReselected;
        bottomView.ItemReselected += OnBottomViewItemReselected;

        // 5. Apply colors according to current theme
        bool isDark = _themeService != null
            ? _themeService.IsDark
            : (Application.Current?.RequestedTheme != AppTheme.Light);
        ApplyThemeColors(bottomView, isDark);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_themeService != null && _themeChangedHandler != null)
            {
                _themeService.ThemeChanged -= _themeChangedHandler;
            }

            if (_bottomView != null)
            {
                ViewCompat.SetOnApplyWindowInsetsListener(_bottomView, null);
                _bottomView.ItemReselected -= OnBottomViewItemReselected;
                _bottomView = null;
            }

            _insetsListener = null;
        }
        base.Dispose(disposing);
    }

    private sealed class BottomNavInsetsListener(int marginH, int baseMarginB)
        : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(global::Android.Views.View? v, WindowInsetsCompat? insets)
        {
            if (v == null || insets == null)
                return insets;

            var systemBars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars());
            int bottomInset = systemBars?.Bottom ?? 0;

            // Keep dock internal padding strictly zero so Material never crushes icon + label
            if (v.PaddingLeft != 0 || v.PaddingTop != 0 || v.PaddingRight != 0 || v.PaddingBottom != 0)
            {
                v.SetPadding(0, 0, 0, 0);
            }

            if (v.LayoutParameters is ViewGroup.MarginLayoutParams lp)
            {
                int targetBottom = baseMarginB + bottomInset;
                if (lp.LeftMargin != marginH || lp.RightMargin != marginH || lp.BottomMargin != targetBottom)
                {
                    lp.SetMargins(marginH, 0, marginH, targetBottom);
                    v.LayoutParameters = lp;
                }
            }

            return insets;
        }
    }

    private static void ApplyThemeColors(BottomNavigationView bottomView, bool isDark)
    {
        var density = bottomView.Context?.Resources?.DisplayMetrics?.Density ?? 1.0f;

        var activeHex = isDark ? "#16C7C7" : "#06474A";
        var inactiveHex = isDark ? "#9BB5B3" : "#849391";
        var bgHex = isDark ? "#073638" : "#FFFFFF";
        var borderHex = isDark ? "#165A5D" : "#E6ECEA";
        var indicatorHex = isDark ? "#0B4A4D" : "#DDF5F2";
        var rippleHex = "#2616C7C7";

        var canvasHex = isDark ? "#042325" : "#F6F7F6";
        var canvasColor = global::Android.Graphics.Color.ParseColor(canvasHex);

        // Synchronize parent background containers so floating dock margins have zero color mismatch
        global::Android.Views.View? current = bottomView.Parent as global::Android.Views.View;
        int depth = 0;
        while (current != null && depth < 3)
        {
            current.SetBackgroundColor(canvasColor);
            current = current.Parent as global::Android.Views.View;
            depth++;
        }

        var states = new int[][]
        {
            new int[] { global::Android.Resource.Attribute.StateChecked },
            new int[] { -global::Android.Resource.Attribute.StateChecked }
        };
        var colors = new int[]
        {
            global::Android.Graphics.Color.ParseColor(activeHex),
            global::Android.Graphics.Color.ParseColor(inactiveHex)
        };
        var colorStateList = new ColorStateList(states, colors);

        bottomView.ItemIconTintList = colorStateList;
        bottomView.ItemTextColor = colorStateList;
        bottomView.ItemActiveIndicatorColor = ColorStateList.ValueOf(global::Android.Graphics.Color.ParseColor(indicatorHex));

        var shape = new GradientDrawable();
        shape.SetShape(ShapeType.Rectangle);
        shape.SetCornerRadius(20 * density);
        shape.SetColor(global::Android.Graphics.Color.ParseColor(bgHex));
        shape.SetStroke((int)(1.2f * density), global::Android.Graphics.Color.ParseColor(borderHex));
        bottomView.Background = shape;

        bottomView.ItemRippleColor = ColorStateList.ValueOf(global::Android.Graphics.Color.ParseColor(rippleHex));
    }

    private static void OnBottomViewItemReselected(object? sender, Google.Android.Material.Navigation.NavigationBarView.ItemReselectedEventArgs e)
    {
        try
        {
            if (Microsoft.Maui.Controls.Shell.Current is AppShell appShell)
            {
                appShell.ResetSubpagesToRoot();
            }
        }
        catch
        {
        }
    }
}
#endif
