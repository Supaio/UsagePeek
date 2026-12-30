using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace UsagePeek
{
    internal enum PetMood
    {
        Normal,
        Nervous,
        Happy
    }

    internal enum PetActivity
    {
        Watching,
        Resting,
        Walking
    }

    internal sealed class PetForm : DpiAwareForm
    {
        private const string WhalePetResourceName =
            "UsagePeek.Assets.PetWhaleMaidCurled.png";
        private const string PhoebePetResourceName =
            "UsagePeek.Assets.PetPhoebeChibi.png";
        private const string ChatGptPetResourceName =
            "UsagePeek.Assets.PetChatGptGirl.png";
        private const string ClaudePetResourceName =
            "UsagePeek.Assets.PetClaudeGirl.png";
        private const string MilkFrogPetResourceName =
            "UsagePeek.Assets.PetMilkFrog.png";
        private const string PettingHandResourceName =
            "UsagePeek.Assets.PetpetHandV2.png";
        private const int WmNcHitTest = 0x0084;
        private const int HtClient = 1;
        private const int HtTransparent = -1;
        private const int WsExLayered = 0x00080000;
        private const int WsExToolWindow = 0x00000080;
        private const int UlwAlpha = 0x00000002;
        private const byte AcSrcOver = 0x00;
        private const byte AcSrcAlpha = 0x01;
        private const int WsExTopMost = 0x00000008;
        private const int WsExTransparent = 0x00000020;
        private const int WsExNoActivate = 0x08000000;
        private const int WsPopup = unchecked((int)0x80000000u);
        private const int WmMouseActivate = 0x0021;
        private const int MaNoActivate = 3;
        private const int SwHide = 0;
        private const int SwShowNoActivate = 4;
        private const string StaleTooltipStatusText = "待同步";
        private static readonly Color StaleTooltipFillColor = Color.FromArgb(236, 22, 26, 36);
        private static readonly Color StaleTooltipBorderColor = Color.FromArgb(46, 255, 255, 255);
        private static readonly Color StaleTooltipTextColor = Color.FromArgb(234, 238, 246);
        private static readonly Color StaleTooltipAmberColor = Color.FromArgb(219, 181, 124);
        private const int PetDesignHeight = 210;
        private const int WindowDesignWidth = 220;
        private const int WindowDesignHeight = 310;
        private const int ClawdWindowDesignHeight = 253;
        private const float ClawdHorizontalMarginDesign = 6f;
        private const float ClawdHappyHorizontalMarginDesign = 1f;
        private const float ClawdBubbleClearanceDesignY = 76f;
        private const float ClawdHappyBubbleClearanceDesignY = 74f;
        private const float ClawdBottomSafeDesignY = 249f;
        private const int PetHintDesignHeight = 20;
        private const int PettingAnimationDurationMilliseconds = 960;
        private const int PettingGestureTimeoutMilliseconds = 700;
        private const int PettingTriggerCooldownMilliseconds = 1050;
        private const int PettingMinimumStrokeDesignPixels = 14;
        private const int PettingMinimumTravelDesignPixels = 34;
        private const int PetSurfaceMinimumYDesign = 86;
        private const int WmDisplayChange = 0x007E;
        private const int DisplayRecoveryDelayMilliseconds = 300;
        private const long TpsPageMilliseconds = 3000;
        private const int NervousUsedPercentThreshold = 80;
        private const int HappyMoodDurationMilliseconds = 6000;
        private const int ResetFallbackMinimumDropPercent = 50;
        private const double RoamingDesignPixelsPerSecond = 30d;
        private const double WalkStartDurationSeconds = 0.24d;
        private const double WalkStopDurationSeconds = 0.42d;
        private const double ClawdTransitionDurationSeconds = 0.16d;
        private const double FrogGlanceFirstDelay = 5d;
        private const double FrogGlanceTurnSeconds = .16d;
        private const double FrogGlanceReturnStart = .64d;
        private const double FrogGlanceDuration = .88d;
        private static readonly Rectangle WhaleContentBounds =
            new Rectangle(26, 31, 1223, 1197);
        private static readonly Rectangle PhoebeContentBounds =
            new Rectangle(34, 120, 366, 380);
        private static readonly Rectangle PettingHandContentBounds =
            new Rectangle(0, 0, 1508, 920);

        private readonly Bitmap whaleImage;
        private readonly Bitmap phoebeImage;
        private readonly Bitmap chatGptImage;
        private readonly Bitmap claudeImage;
        private readonly Bitmap milkFrogImage;
        private readonly Bitmap pettingHandImage;
        private readonly Color whaleAverageColor;
        private readonly Color phoebeAverageColor;
        private readonly Color chatGptAverageColor;
        private readonly Color claudeAverageColor;
        private readonly Color milkFrogAverageColor;
        private Color clawdAverageColor;
        private PetGifAnimation clawdIdle;
        private PetGifAnimation clawdWalking;
        private PetGifAnimation clawdHappy;
        private PetGifAnimation clawdNervous;
        private PetGifAnimation clawdTyping;
        private PetGifAnimation currentClawdAnimation;
        private double clawdAnimationStartedAt;
        private PetGifAnimation lastRenderedClawdClip;
        private bool lastRenderedClawdMirror;
        private bool hasLastClawdBodyPosition;
        private float lastClawdBodyDesignX;
        private float lastClawdBodyBottomDesignY;
        private float clawdCatchOffsetX;
        private float clawdCatchOffsetY;
        private SolidBrush workEffectBrush;
        private Pen workEffectPen;
        private readonly Timer displayRecoveryTimer;
        private readonly AnimationFrameClock desktopMotionTimer;
        private readonly Stopwatch pettingStopwatch;
        private readonly Stopwatch moodStopwatch;
        private readonly Stopwatch desktopMotionStopwatch;
        private readonly Random desktopMotionRandom;
        private PetActivity desktopActivity;
        private bool autoMoveEnabled = true;
        private bool facingLeft;
        private double animationSeconds;
        private double otherFormFrameAccumulator;
        // Negative while waiting, nonnegative while playing the glance.
        private double frogGlanceTime = -FrogGlanceFirstDelay;
        private float walkingBlend;
        private float workingBlend;
        private float nervousBlend;
        private float happyBlend;
        private double walkStartTime = -1d;
        private double walkStopTime = -1d;
        private float walkStopStrength;
        private double walkElapsedSeconds;
        private float lastLocalWalkSpeed;
        private float inertiaX;
        private float inertiaVelX;
        private float inertiaY;
        private float inertiaVelY;
        private float turnImpulse;
        private float lastGaitSpeedFactor = 1f;
        private int clawdTransitionKind;
        private double clawdTransitionTime = -1d;
        private bool previousOutputActive;
        private PetRigAnimation rigAnimation;
        private double roamingFractionalX;
        private double roamingSecondsRemaining;
        private double roamingRestSeconds;
        private float watchingTilt;
        private Bitmap sourceImage;
        private Rectangle sourceContentBounds;
        private Bitmap renderedImage;
        private LayeredPetSurface layeredSurface;
        private Bitmap usageBubbleImage;
        private DateTime holidayDate;
        private HolidayOutfit outfit;
        private readonly Stopwatch tpsRotationClock = new Stopwatch();
        private string latestTpsText;
        private string latestTpsCaption;
        private string visibleTpsText;
        private string visibleTpsCaption;
        private bool combinedTpsMode;
        private bool outputActive;
        private UsageSnapshot geminiQuota;
        private UsageSnapshot claudeGptQuota;
        private UsageSnapshot visibleAntigravityQuota;
        private bool codexIsStale;
        private DateTime? codexFetchedAtUtc;
        private bool geminiQuotaStale;
        private bool claudeGptQuotaStale;
        private bool bubbleHovered;
        private Point lastBubbleHoverScreenCursor;
        private bool staleTooltipVisible;
        private string cachedStaleTooltipLayoutKey;
        private StaleTooltipLayout cachedStaleTooltipLayout;
#if USAGEPEEK_QA
        private string staleTooltipText;
        private string staleTooltipPrefixText;
        private Rectangle staleTooltipBounds;
#endif
        private PetStaleTooltipWindow staleTooltip;
#if USAGEPEEK_QA
        private long presentedFrames;
#endif
        private string animationDisplayName;
        private readonly PointF[] overlayAnchors = new PointF[2];
#if USAGEPEEK_QA
        private PointF currentSweatAnchor;
#endif
        private PointF currentHeadAnchor;
        private Point dragStartCursor;
        private Point dragStartWindow;
        private bool dragging;
        private bool moved;
        private bool quotaCirclePressed;
        private bool antigravityCirclePressed;
        private bool quotaRefreshInProgress;
        private bool antigravityRefreshInProgress;
        private double quotaRefreshAnimationSeconds;
        private int? primaryUsedPercent;
        private int? secondaryUsedPercent;
        private DateTime? primaryResetsAtUtc;
        private DateTime? secondaryResetsAtUtc;
        private int? livePrimaryUsedPercent;
        private int? liveSecondaryUsedPercent;
        private DateTime? livePrimaryResetsAtUtc;
        private DateTime? liveSecondaryResetsAtUtc;
        private bool hasLiveUsageBaseline;
        private PetAppearance petAppearance;
        private PetUsageDisplayMode usageDisplayMode;
        private bool singleQuotaWindow;
#if USAGEPEEK_QA
        private bool weeklyWatermarkVisible = true;
#endif
        private string quotaPresentationKey;
        private float? quotaArcFromPercent;
        private float? quotaArcToPercent;
        private int? quotaWeeklyFromPercent;
        private int? quotaWeeklyToPercent;
        private double quotaTransitionSeconds;
        private bool quotaArcAnimating;
        private bool quotaWeeklyAnimating;
        private readonly Bitmap[] quotaValueImages = new Bitmap[2];
        private readonly string[] quotaValueImageKeys = new string[2];
        private ImageAttributes quotaValueOpacity;
        private readonly ColorMatrix quotaValueColorMatrix = new ColorMatrix();
        private const double QuotaArcDurationSeconds = 0.75d;
        private const double QuotaWeeklyArrowStartSeconds = 0.28d;
        private const double QuotaWeeklyArrowFadeSeconds = 0.08d;
        private const double QuotaWeeklyArrowEndSeconds =
            QuotaWeeklyArrowStartSeconds + 1.2d + QuotaWeeklyArrowFadeSeconds * 2d;
        private const double QuotaWeeklyDurationSeconds = QuotaWeeklyArrowEndSeconds + 0.38d;
        private const double QuotaRefreshRotationSeconds = 1.2d;
        private string shortQuotaLabel = "5h";
        private string secondaryQuotaLabel = "7d";
        private int petScalePercent;
        private PetMood mood;
        private float moodAnimationProgress;
        private bool pettingActive;
        private float pettingProgress;
        private float pettingContactXRatio;
        private bool pettingGestureTracking;
        private bool pettingGestureHasReversed;
        private bool hasPettingTriggerTick;
        private int pettingGestureLastX;
        private int pettingGestureLastTick;
        private int pettingGestureDirection;
        private int pettingGestureSegmentDistance;
        private int pettingGestureTotalDistance;
        private int lastPettingTriggerTick;

        internal bool LayeredImageApplied { get; private set; }

        public event EventHandler DetailsRequested;
        public event EventHandler RefreshRequested;
        public event EventHandler AntigravityRefreshRequested;
        public event EventHandler LocationCommitted;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr windowHandle,
            IntPtr destinationDc,
            ref NativePoint destinationPoint,
            ref NativeSize size,
            IntPtr sourceDc,
            ref NativePoint sourcePoint,
            int colorKey,
            ref BlendFunction blend,
            int flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter,
            int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int commandShow);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(
            IntPtr window, StringBuilder className, int maximumLength);

        [DllImport("user32.dll")]
        private static extern uint GetQueueStatus(uint flags);

        private const uint QsKey = 0x0001u;
        private const uint QsMouseButton = 0x0004u;
        private const uint QsPaint = 0x0020u;

        public PetForm()
        {
            whaleImage = LoadPetImage(PetAppearance.WhaleMaid);
            phoebeImage = LoadPetImage(PetAppearance.PhoebeChibi);
            chatGptImage = LoadPetImage(PetAppearance.ChatGptGirl);
            claudeImage = LoadPetImage(PetAppearance.ClaudeGirl);
            milkFrogImage = LoadPetImage(PetAppearance.MilkFrog);
            pettingHandImage = LoadPettingHandImage();
            whaleAverageColor = CalculateArtworkAverageColor(whaleImage);
            phoebeAverageColor = CalculateArtworkAverageColor(phoebeImage);
            chatGptAverageColor = CalculateArtworkAverageColor(chatGptImage);
            claudeAverageColor = CalculateArtworkAverageColor(claudeImage);
            milkFrogAverageColor = CalculateArtworkAverageColor(milkFrogImage);
            sourceImage = whaleImage;
            sourceContentBounds = WhaleContentBounds;
            petAppearance = PetAppearance.WhaleMaid;
            rigAnimation = new PetRigAnimation(sourceImage, sourceContentBounds, petAppearance);
            usageDisplayMode = PetUsageDisplayMode.Remaining;
            petScalePercent = 100;
            pettingContactXRatio = 0.62f;
            pettingStopwatch = new Stopwatch();
            displayRecoveryTimer = new Timer();
            displayRecoveryTimer.Interval =
                DisplayRecoveryDelayMilliseconds;
            displayRecoveryTimer.Tick += RecoverDisplayLocation;
            moodStopwatch = new Stopwatch();
            desktopMotionRandom = new Random();
            desktopMotionStopwatch = new Stopwatch();
            desktopMotionTimer = new AnimationFrameClock(this, AdvanceDesktopMotion);
            mood = PetMood.Normal;
            Text = "UsagePeek 桌宠";
            ClientSize = new Size(WindowDesignWidth, WindowDesignHeight);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Hand;

            MouseDown += BeginDrag;
            MouseMove += ContinueDrag;
            MouseMove += TrackBubbleHover;
            MouseMove += TrackHoverPetting;
            MouseUp += EndDrag;
            MouseLeave += delegate
            {
                ResetPettingGesture();
                if (bubbleHovered)
                {
                    bubbleHovered = false;
                    UpdateStaleTooltip();
                }
            };
            InitializeDpiLayout();
        }

        public void SetUsage(UsageSnapshot snapshot)
        {
            SetQuotaPresentation(snapshot);
            CompleteQuotaTransition();
            int? nextPrimaryUsedPercent = ReadUsedPercent(
                snapshot == null ? null : snapshot.Primary);
            int? nextSecondaryUsedPercent = ReadUsedPercent(
                snapshot == null ? null : snapshot.Secondary);
            ApplyUsage(nextPrimaryUsedPercent,
                nextSecondaryUsedPercent,
                ReadResetAt(snapshot == null ? null : snapshot.Primary),
                ReadResetAt(snapshot == null ? null : snapshot.Secondary), false, true);
        }

        public void SetCodexTps(bool active, double? tokensPerSecond, bool isPreviousTurn)
        {
            combinedTpsMode = false;
            outputActive = active;
            if (!active)
            {
                tpsRotationClock.Reset();
                latestTpsText = null;
                latestTpsCaption = null;
            }
            else
            {
                if (!tpsRotationClock.IsRunning) tpsRotationClock.Start();
                latestTpsText = tokensPerSecond.HasValue
                    ? "≈ " + FormatTps(tokensPerSecond.Value) + " TPS"
                    : "— TPS";
                latestTpsCaption = !tokensPerSecond.HasValue ? "采样中"
                    : isPreviousTurn ? "上一轮参考" : "输出均速";
            }
            if (UpdateTpsPage(tpsRotationClock.ElapsedMilliseconds) && Visible && !dragging)
                ApplyLayeredImage();
        }

        public void SetAntigravityQuotas(UsageSnapshot gemini, UsageSnapshot claudeGpt)
        {
            bool nextGeminiStale = gemini != null && gemini.IsStale;
            bool nextClaudeStale = claudeGpt != null && claudeGpt.IsStale;
            if ((geminiQuota == null ? (DateTime?)null : geminiQuota.FetchedAtUtc) ==
                (gemini == null ? (DateTime?)null : gemini.FetchedAtUtc) &&
                (claudeGptQuota == null ? (DateTime?)null : claudeGptQuota.FetchedAtUtc) ==
                (claudeGpt == null ? (DateTime?)null : claudeGpt.FetchedAtUtc) &&
                (geminiQuota == null ? 0 : geminiQuota.QuotaRevision) == (gemini == null ? 0 : gemini.QuotaRevision) &&
                (claudeGptQuota == null ? 0 : claudeGptQuota.QuotaRevision) == (claudeGpt == null ? 0 : claudeGpt.QuotaRevision) &&
                geminiQuotaStale == nextGeminiStale &&
                claudeGptQuotaStale == nextClaudeStale) return;
            geminiQuota = gemini;
            claudeGptQuota = claudeGpt;
            geminiQuotaStale = nextGeminiStale;
            claudeGptQuotaStale = nextClaudeStale;
            if (UpdateTpsPage(tpsRotationClock.ElapsedMilliseconds) && Visible && !dragging)
                ApplyLayeredImage();
            UpdateStaleTooltip();
        }

        public void SetTotalTps(bool active, double? codex, double? antigravity)
        {
            combinedTpsMode = true;
            outputActive = active;
            if (active || geminiQuota != null || claudeGptQuota != null)
            {
                if (!tpsRotationClock.IsRunning) tpsRotationClock.Start();
            }
            else tpsRotationClock.Reset();

            if (active)
            {
                double rate = codex.GetValueOrDefault() + antigravity.GetValueOrDefault();
                latestTpsText = codex.HasValue || antigravity.HasValue ? "≈ " + FormatTps(rate) + " TPS" : "— TPS";
                latestTpsCaption = codex.HasValue && antigravity.HasValue ? "总 TPS · Codex + AGY"
                    : codex.HasValue ? "总 TPS · 仅 Codex" : antigravity.HasValue ? "总 TPS · 仅 AGY" : "总 TPS · 采样中";
            }
            else
            {
                latestTpsText = null;
                latestTpsCaption = null;
            }
            if (UpdateTpsPage(tpsRotationClock.ElapsedMilliseconds) && Visible && !dragging)
                ApplyLayeredImage();
        }

        public void SetAntigravityRefreshInProgress(bool refresh)
        {
            if (antigravityRefreshInProgress == refresh) return;
            antigravityRefreshInProgress = refresh;
            if (refresh) quotaRefreshAnimationSeconds = 0d;
            if (visibleAntigravityQuota != null) InvalidateUsageBubble();
        }

        private static string FormatTps(double rate)
        {
            if (rate >= 1000000d) return (rate / 1000000d).ToString("0.#", CultureInfo.InvariantCulture) + "M";
            if (rate >= 1000d) return (rate / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "K";
            return rate.ToString("0.#", CultureInfo.InvariantCulture);
        }

        internal bool UpdateTpsPage(long elapsedMilliseconds)
        {
            long slot = Math.Max(0L, elapsedMilliseconds) / TpsPageMilliseconds;
            bool showTps = slot % 2 == 0;
            UsageSnapshot antigravity = null;
            if (combinedTpsMode)
            {
                int quotaPages = (geminiQuota != null ? 1 : 0) + (claudeGptQuota != null ? 1 : 0);
                int pages = 1 + quotaPages + (latestTpsText != null ? 1 : 0);
                int page = (int)(slot % pages);
                if (page > 0 && page <= quotaPages)
                    antigravity = page == 1 && geminiQuota != null ? geminiQuota : claudeGptQuota;
                showTps = page > quotaPages;
            }
            string text = showTps ? latestTpsText : null;
            string caption = showTps ? latestTpsCaption : null;
            if (text == visibleTpsText && caption == visibleTpsCaption && antigravity == visibleAntigravityQuota) return false;
            visibleTpsText = text;
            visibleTpsCaption = caption;
            visibleAntigravityQuota = antigravity;
            InvalidateUsageBubble();
            UpdateStaleTooltip();
            return true;
        }

        public void SetLiveUsage(UsageSnapshot snapshot)
        {
            string previousPresentation = quotaPresentationKey;
            SetQuotaPresentation(snapshot);
            int? nextPrimaryUsedPercent = ReadUsedPercent(
                snapshot == null ? null : snapshot.Primary);
            int? nextSecondaryUsedPercent = ReadUsedPercent(
                snapshot == null ? null : snapshot.Secondary);
            DateTime? nextPrimaryReset = ReadResetAt(
                snapshot == null ? null : snapshot.Primary);
            DateTime? nextSecondaryReset = ReadResetAt(
                snapshot == null ? null : snapshot.Secondary);

            bool quotaReset = hasLiveUsageBaseline &&
                (HasQuotaWindowReset(
                    livePrimaryUsedPercent, livePrimaryResetsAtUtc,
                    nextPrimaryUsedPercent, nextPrimaryReset) ||
                HasQuotaWindowReset(
                    liveSecondaryUsedPercent, liveSecondaryResetsAtUtc,
                    nextSecondaryUsedPercent, nextSecondaryReset));

            bool animate = hasLiveUsageBaseline && snapshot != null && !snapshot.IsStale &&
                previousPresentation == quotaPresentationKey;
            BeginQuotaTransition(nextPrimaryUsedPercent, nextSecondaryUsedPercent, animate);

            livePrimaryUsedPercent = nextPrimaryUsedPercent;
            liveSecondaryUsedPercent = nextSecondaryUsedPercent;
            livePrimaryResetsAtUtc = nextPrimaryReset;
            liveSecondaryResetsAtUtc = nextSecondaryReset;
            hasLiveUsageBaseline = nextPrimaryUsedPercent.HasValue ||
                nextSecondaryUsedPercent.HasValue;

            ApplyUsage(nextPrimaryUsedPercent,
                nextSecondaryUsedPercent,
                nextPrimaryReset, nextSecondaryReset, quotaReset, false);
        }

        private void SetQuotaPresentation(UsageSnapshot snapshot)
        {
            if (snapshot != null) snapshot.NormalizeQuotaWindows();
            codexIsStale = snapshot != null && snapshot.IsStale;
            codexFetchedAtUtc = snapshot == null ? (DateTime?)null : snapshot.FetchedAtUtc;
            singleQuotaWindow = snapshot != null && snapshot.Primary == null &&
                (snapshot.Secondary != null || snapshot.IsProPlan());
            shortQuotaLabel = snapshot != null && snapshot.Primary != null
                ? snapshot.Primary.GetCompactLabel("5h") : "5h";
            secondaryQuotaLabel = snapshot != null && snapshot.Secondary != null
                ? snapshot.Secondary.GetCompactLabel("7d") : "7d";
            quotaPresentationKey = (snapshot == null ? "" :
                (snapshot.ProviderId ?? "") + "|" + (snapshot.PlanType ?? "").Trim().ToLowerInvariant()) +
                "|" + singleQuotaWindow + "|" + shortQuotaLabel + "|" + secondaryQuotaLabel;
        }

        private bool QuotaTransitionActive
        {
            get { return quotaArcAnimating || quotaWeeklyAnimating; }
        }

        private bool WeeklyQuotaExhausted
        {
            get { return secondaryUsedPercent >= 100; }
        }

        private float? AnimatedArcPercent
        {
            get
            {
                if (WeeklyQuotaExhausted) return 0f;
                if (!quotaArcAnimating)
                    return GetDisplayedPercent(singleQuotaWindow
                        ? secondaryUsedPercent : primaryUsedPercent);
                double progress = Math.Min(1d, quotaTransitionSeconds / QuotaArcDurationSeconds);
                float eased = (float)(progress * progress * (3d - 2d * progress));
                return quotaArcFromPercent.Value +
                    (quotaArcToPercent.Value - quotaArcFromPercent.Value) * eased;
            }
        }

        private void BeginQuotaTransition(int? nextPrimary, int? nextSecondary, bool animate)
        {
            if (animate && QuotaTransitionActive && nextPrimary == primaryUsedPercent &&
                nextSecondary == secondaryUsedPercent) return;
            float? previousArc = AnimatedArcPercent;
            int? previousWeekly = quotaWeeklyAnimating && quotaTransitionSeconds < QuotaWeeklyArrowEndSeconds
                ? quotaWeeklyFromPercent : GetDisplayedPercent(secondaryUsedPercent);
            int? nextArc = GetDisplayedPercent(singleQuotaWindow ? nextSecondary : nextPrimary);
            int? nextWeekly = GetDisplayedPercent(nextSecondary);
            quotaArcFromPercent = previousArc;
            quotaArcToPercent = nextArc;
            quotaWeeklyFromPercent = previousWeekly;
            quotaWeeklyToPercent = nextWeekly;
            quotaTransitionSeconds = 0d;
            quotaArcAnimating = animate && previousArc.HasValue && nextArc.HasValue &&
                Math.Abs(previousArc.Value - nextArc.Value) > 0.001f;
            quotaWeeklyAnimating = animate && previousWeekly.HasValue && nextWeekly.HasValue &&
                previousWeekly != nextWeekly;
        }

        private void CompleteQuotaTransition()
        {
            quotaArcAnimating = false;
            quotaWeeklyAnimating = false;
            quotaTransitionSeconds = QuotaWeeklyDurationSeconds;
            InvalidateUsageBubble();
        }

        private void AdvanceQuotaTransition(double elapsedSeconds)
        {
            if (!QuotaTransitionActive) return;
            quotaTransitionSeconds += Math.Max(0d, elapsedSeconds);
            if (quotaTransitionSeconds >= QuotaArcDurationSeconds) quotaArcAnimating = false;
            if (quotaTransitionSeconds >= QuotaWeeklyDurationSeconds) quotaWeeklyAnimating = false;
            if (!QuotaTransitionActive) InvalidateUsageBubble();
        }

        private void ApplyUsage(
            int? nextPrimaryUsedPercent,
            int? nextSecondaryUsedPercent,
            DateTime? nextPrimaryReset,
            DateTime? nextSecondaryReset,
            bool quotaReset,
            bool snapMoodBlend)
        {
            primaryUsedPercent = nextPrimaryUsedPercent;
            secondaryUsedPercent = nextSecondaryUsedPercent;
            primaryResetsAtUtc = nextPrimaryReset;
            secondaryResetsAtUtc = nextSecondaryReset;
            InvalidateUsageBubble();
            if (quotaReset)
            {
                StartHappyMood();
            }
            else if (mood != PetMood.Happy)
            {
                mood = GetPersistentMood();
                if (snapMoodBlend)
                {
                    nervousBlend = mood == PetMood.Nervous ? 1f : 0f;
                    happyBlend = 0f;
                }
            }
            ApplyLayeredImage();
            UpdateStaleTooltip();
        }

        internal void UpdateHoliday(DateTime localDate)
        {
            if (holidayDate == localDate.Date) return;
            holidayDate = localDate.Date;
            PetHoliday holiday = PetHolidays.On(holidayDate);
            if (holiday == (outfit == null ? PetHoliday.None : outfit.Holiday)) return;
            SetOutfit(holiday);
            InvalidateUsageBubble();
            if (Visible) ApplyLayeredImage();
        }

        private void SetOutfit(PetHoliday holiday)
        {
            var replacement = holiday == PetHoliday.None ? null : new HolidayOutfit(holiday, petAppearance);
            if (outfit != null) outfit.Dispose();
            outfit = replacement;
        }

        public void SetAppearance(PetAppearance value)
        {
            if (value == PetAppearance.Clawd && clawdIdle == null)
            {
                clawdWalking = new PetGifAnimation("clawd-crab-walking.gif", 1.08f, 64.5f, 77f, true);
                clawdHappy = new PetGifAnimation("clawd-happy.gif", 1.70f, 64.0f, 108f, false, 16);
                clawdNervous = new PetGifAnimation("clawd-working-confused.gif", 1.44f, 81.0f, 109f, false, 0, true, true);
                clawdTyping = new PetGifAnimation("clawd-working-typing.gif", 1.46f, 59.5f, 120f);
                clawdIdle = new PetGifAnimation("clawd-idle-living.gif", 1.30f, 64.0f, 84f, false, 0, true, false);
                clawdAverageColor = CalculateArtworkAverageColor(clawdIdle.FrameAt(0d));
            }
            InvalidateUsageBubble();
            bool changed = petAppearance != value;
            bool resize = (petAppearance == PetAppearance.Clawd) != (value == PetAppearance.Clawd);
            petAppearance = value;
            switch (value)
            {
                case PetAppearance.Clawd:
                    sourceImage = clawdIdle.FrameAt(0d);
                    break;
                case PetAppearance.ClaudeGirl:
                    sourceImage = claudeImage;
                    break;
                case PetAppearance.MilkFrog:
                    sourceImage = milkFrogImage;
                    break;
                case PetAppearance.ChatGptGirl:
                    sourceImage = chatGptImage;
                    break;
                case PetAppearance.PhoebeChibi:
                    sourceImage = phoebeImage;
                    break;
                default:
                    sourceImage = whaleImage;
                    break;
            }
            sourceContentBounds = value == PetAppearance.WhaleMaid
                ? WhaleContentBounds
                : value == PetAppearance.PhoebeChibi
                ? PhoebeContentBounds
                : new Rectangle(Point.Empty, sourceImage.Size);
            if (changed)
            {
                if (outfit != null) SetOutfit(outfit.Holiday);
                PetRigAnimation nextRig = value == PetAppearance.Clawd ? null :
                    new PetRigAnimation(sourceImage, sourceContentBounds, petAppearance);
                if (rigAnimation != null) rigAnimation.Dispose();
                rigAnimation = nextRig;
                currentClawdAnimation = null;
                animationSeconds = 0d;
                ResetMotionDynamics(true);
                frogGlanceTime = -FrogGlanceFirstDelay;
            }
            if (resize) SetScalePercent(petScalePercent);
            else ApplyLayeredImage();
        }

        private int DesignHeight
        {
            get { return petAppearance == PetAppearance.Clawd ? ClawdWindowDesignHeight : WindowDesignHeight; }
        }

        public void SetUsageDisplayMode(PetUsageDisplayMode value)
        {
            CompleteQuotaTransition();
            usageDisplayMode = value;
            InvalidateUsageBubble();
            ApplyLayeredImage();
        }

        public void SetRefreshing(bool value)
        {
            if (IsDisposed || Disposing) return;
            bool changed = quotaRefreshInProgress != value;
            if (changed && value) quotaRefreshAnimationSeconds = 0d;
            quotaRefreshInProgress = value;
            if (!dragging)
                Cursor = value ? Cursors.AppStarting : Cursors.Hand;
            if (changed)
            {
                InvalidateUsageBubble();
                ApplyLayeredImage();
            }
        }

        public void SetAlwaysOnTop(bool enabled)
        {
            TopMost = enabled;
            if (staleTooltip != null) staleTooltip.SyncTopMost(enabled);
        }

        public void SetAutoMoveEnabled(bool enabled)
        {
            if (autoMoveEnabled == enabled) return;
            autoMoveEnabled = enabled;
            ResetDesktopMotion();
            ResetMotionDynamics(false);
            walkingBlend = 0f;
            ApplyLayeredImage();
        }

        public void BringToFrontWithoutActivation()
        {
            const uint SwpNoSize = 0x0001;
            const uint SwpNoMove = 0x0002;
            const uint SwpNoActivate = 0x0010;
            if (Visible && IsHandleCreated)
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                    SwpNoSize | SwpNoMove | SwpNoActivate);
        }

        public void SetScalePercent(int value)
        {
            int clamped = Math.Max(
                DisplayModePreference.MinimumPetScalePercent,
                Math.Min(DisplayModePreference.MaximumPetScalePercent,
                    value));
            Rectangle oldBounds = Bounds;
            petScalePercent = clamped;
            ApplyScaledClientSize();

            if (Visible && oldBounds.Width > 0 && oldBounds.Height > 0)
            {
                Point centered = new Point(
                    oldBounds.Left + (oldBounds.Width - Width) / 2,
                    oldBounds.Top + (oldBounds.Height - Height) / 2);
                Rectangle area = Screen.FromRectangle(oldBounds).WorkingArea;
                Location = ClampToWorkArea(centered, area);
            }
            ApplyLayeredImage();
            UpdateStaleTooltip();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= WsExLayered | WsExToolWindow;
                return parameters;
            }
        }

        public void ShowAtPreferredLocation(Point? preferredLocation)
        {
            Screen target = preferredLocation.HasValue
                ? Screen.FromPoint(preferredLocation.Value)
                : Screen.FromPoint(Cursor.Position);
            PrepareForScreen(target);
            Rectangle area = target.WorkingArea;
            Point location = preferredLocation.HasValue
                ? ClampToWorkArea(preferredLocation.Value, area)
                : new Point(
                    Math.Max(area.Left + 12, area.Right - Width - 24),
                    Math.Max(area.Top + 12, area.Bottom - Height - 18));
            Location = location;

            if (!Visible)
            {
                Show();
            }
            ApplyLayeredImage();
            BringToFront();
            if (preferredLocation.HasValue &&
                Location != preferredLocation.Value)
            {
                RaiseLocationCommitted();
            }
        }

#if USAGEPEEK_QA
        internal static Bitmap LoadPetImageForTesting()
        {
            return LoadPetImage(PetAppearance.WhaleMaid);
        }

        internal static Bitmap LoadPetImageForTesting(
            PetAppearance appearance)
        {
            return LoadPetImage(appearance);
        }

        internal static Bitmap LoadPettingHandImageForTesting()
        {
            return LoadPettingHandImage();
        }

        internal Bitmap RenderImageForTesting()
        {
            return RenderImage(ClientSize.Width, ClientSize.Height);
        }

        internal Bitmap RenderWithoutWeeklyWatermarkForTesting()
        {
            bool previous = weeklyWatermarkVisible;
            weeklyWatermarkVisible = false;
            InvalidateUsageBubble();
            try { return RenderImage(ClientSize.Width, ClientSize.Height); }
            finally
            {
                weeklyWatermarkVisible = previous;
                InvalidateUsageBubble();
            }
        }

        internal string UsageSummaryForTesting
        {
            get
            {
                string qualifier = usageDisplayMode ==
                    PetUsageDisplayMode.Remaining ? "剩余" : "已用";
                if (singleQuotaWindow)
                    return secondaryQuotaLabel + " " + qualifier + " " +
                        FormatPercent(GetDisplayedPercent(secondaryUsedPercent));
                return shortQuotaLabel + " " + qualifier + " " +
                    FormatPercent(GetDisplayedPercent(primaryUsedPercent)) +
                    " · " + secondaryQuotaLabel + " " + qualifier + " " +
                    FormatPercent(GetDisplayedPercent(secondaryUsedPercent));
            }
        }

        internal PetAppearance AppearanceForTesting
        {
            get { return petAppearance; }
        }

        internal string ResetDatesForTesting
        {
            get
            {
                if (singleQuotaWindow) return FormatResetDate(secondaryResetsAtUtc);
                return FormatResetDate(primaryResetsAtUtc) + " | " +
                    FormatResetDate(secondaryResetsAtUtc);
            }
        }

        internal int ScalePercentForTesting
        {
            get { return petScalePercent; }
        }

        internal bool IsPettingForTesting
        {
            get { return pettingActive; }
        }

        internal PetMood MoodForTesting
        {
            get { return mood; }
        }

        internal PetActivity ActivityForTesting
        {
            get { return desktopActivity; }
        }

        internal bool FacingLeftForTesting
        {
            get { return facingLeft; }
        }
#endif

        private bool MirrorArtwork
        {
            // Claude's original pose faces left; the other poses use the
            // existing right-facing/frontal convention.
            get { return facingLeft != (petAppearance == PetAppearance.ClaudeGirl); }
        }

#if USAGEPEEK_QA
        internal bool ArtworkMirroredForTesting
        {
            get { return MirrorArtwork != (petAppearance == PetAppearance.Clawd && SelectClawdAnimation().FacesLeft); }
        }

        internal bool DesktopMotionTimerEnabledForTesting
        {
            get { return desktopMotionTimer.Enabled; }
        }

        internal bool HasContinuousAnimationForTesting
        {
            get { return rigAnimation != null; }
        }

        internal double AnimationTimeForTesting
        {
            get { return animationSeconds; }
        }
#endif

        internal float FrogGlanceAmount
        {
            get
            {
                if (petAppearance != PetAppearance.MilkFrog || frogGlanceTime < 0d ||
                    pettingActive || mood == PetMood.Happy)
                    return 0f;
                return SmoothStep((float)(frogGlanceTime / FrogGlanceTurnSeconds)) *
                    (1f - SmoothStep((float)((frogGlanceTime - FrogGlanceReturnStart) /
                        (FrogGlanceDuration - FrogGlanceReturnStart))));
            }
        }

#if USAGEPEEK_QA
        internal bool IsUsageTransitionActiveForTesting
        {
            get { return QuotaTransitionActive; }
        }

        internal float? DisplayedArcPercentForTesting
        {
            get { return AnimatedArcPercent; }
        }

        internal int WeeklyTransitionDirectionForTesting
        {
            get { return quotaWeeklyAnimating
                ? Math.Sign(quotaWeeklyToPercent.Value - quotaWeeklyFromPercent.Value) : 0; }
        }

        internal void AdvanceUsageTransitionForTesting(double elapsedSeconds)
        {
            AdvanceQuotaTransition(elapsedSeconds);
        }

        internal float WalkingBlendForTesting
        {
            get { return walkingBlend; }
        }

        internal float WorkingBlendForTesting
        {
            get { return workingBlend; }
        }

        internal float WalkStartImpulseForTesting
        {
            get { return EvaluateWalkAnticipation(); }
        }

        internal float WalkStopSettleForTesting
        {
            get { return EvaluateWalkStop(); }
        }

        internal float SecondaryInertiaXForTesting
        {
            get { return inertiaX; }
        }

        internal float SecondaryInertiaYForTesting
        {
            get { return inertiaY; }
        }

        internal float PettingContactForTesting
        {
            get { return pettingActive ? PetRigAnimation.EvaluatePettingContact(pettingProgress) : 0f; }
        }

        internal float GaitSpeedFactorForTesting
        {
            get { return lastGaitSpeedFactor; }
        }

        internal string ClawdAnimationNameForTesting
        {
            get { return petAppearance == PetAppearance.Clawd && clawdIdle != null ? SelectClawdAnimation().FileName : null; }
        }

        internal int ClawdFrameIndexForTesting
        {
            get
            {
                if (petAppearance != PetAppearance.Clawd || clawdIdle == null) return -1;
                PetGifAnimation clip = SelectClawdAnimation();
                double elapsed = currentClawdAnimation == clip && !pettingActive
                    ? animationSeconds - clawdAnimationStartedAt : 0d;
                return clip.FrameIndexAt(elapsed);
            }
        }

        internal bool ClawdUsesMirroredSymbolFrameForTesting
        {
            get
            {
                if (petAppearance != PetAppearance.Clawd || clawdIdle == null) return false;
                PetGifAnimation clip = SelectClawdAnimation();
                bool mirror = MirrorArtwork != clip.FacesLeft;
                return mirror && clip.HasMirroredSymbolFrameForTesting(ClawdFrameIndexForTesting);
            }
        }

        internal int ClawdConnectedLimbFrameCountForTesting
        {
            get
            {
                if (petAppearance != PetAppearance.Clawd || clawdIdle == null) return 0;
                return SelectClawdAnimation().ConnectedLimbFrameCountForTesting;
            }
        }

        internal int ClawdMirroredSymbolFrameCountForTesting
        {
            get
            {
                if (petAppearance != PetAppearance.Clawd || clawdIdle == null) return 0;
                return SelectClawdAnimation().MirroredSymbolFrameCountForTesting;
            }
        }

        internal long PresentedFramesForTesting
        {
            get { return presentedFrames; }
        }

        internal int TargetFramesPerSecondForTesting
        {
            get { return desktopMotionTimer.FramesPerSecond; }
        }

        internal PointF SweatAnchorForTesting
        {
            get { return currentSweatAnchor; }
        }

        internal PointF HeadAnchorForTesting
        {
            get { return currentHeadAnchor; }
        }

        internal void AdvanceDesktopMotionForTesting(
            bool desktopIsActive, Point cursor, Rectangle workArea,
            double elapsedSeconds, bool interactionPaused)
        {
            UpdateDesktopMotion(desktopIsActive, cursor,
                workArea, elapsedSeconds,
                interactionPaused || pettingActive || mood == PetMood.Happy);
        }

        internal string MoodHintForTesting
        {
            get { return GetMoodHint(); }
        }

        internal bool RegisterPettingMotionForTesting(int x, int tick)
        {
            bool triggered = RegisterPettingMotion(x, tick);
            if (triggered)
            {
                StartPettingAnimation(x);
            }
            return triggered;
        }

        internal void SetPettingProgressForTesting(float? progress)
        {
            pettingStopwatch.Reset();
            if (progress.HasValue)
            {
                pettingActive = true;
                pettingProgress = Math.Max(0f,
                    Math.Min(1f, progress.Value));
            }
            else
            {
                pettingActive = false;
                pettingProgress = 0f;
                ResetMotionDynamics(false);
            }
            ApplyLayeredImage();
        }

        internal void SetMoodForTesting(
            PetMood value, float animationProgress)
        {
            moodStopwatch.Reset();
            mood = value;
            moodAnimationProgress = Math.Max(0f,
                Math.Min(1f, animationProgress));
            nervousBlend = value == PetMood.Nervous ? 1f : 0f;
            happyBlend = value == PetMood.Happy ? 1f : 0f;
            ApplyLayeredImage();
        }

        internal void CompleteHappyMoodForTesting()
        {
            CompleteHappyMood();
        }

        internal Point ClampLocationForTesting(Point value, Rectangle area)
        {
            return ClampToWorkArea(value, area);
        }

        internal bool EnsureVisibleInWorkAreaForTesting(Rectangle area)
        {
            return EnsureVisibleInWorkArea(area);
        }

        internal bool StaleTooltipVisibleForTesting
        {
            get { return staleTooltipVisible; }
        }

        internal string StaleTooltipTextForTesting
        {
            get { return staleTooltipText; }
        }

        internal Rectangle StaleTooltipBoundsForTesting
        {
            get { return staleTooltipBounds; }
        }

        internal bool StaleTooltipLayeredAppliedForTesting
        {
            get { return staleTooltip != null && staleTooltip.LayeredImageApplied; }
        }

        internal Bitmap RenderStaleTooltipForTesting()
        {
            if (!staleTooltipVisible || string.IsNullOrEmpty(staleTooltipPrefixText)) return null;
            return RenderStaleTooltipBitmap(staleTooltipPrefixText, StaleTooltipStatusText,
                Math.Max(1f, DpiScaleFactor));
        }
#endif

        internal bool EnsureVisibleOnAvailableScreen()
        {
            if (!Visible)
            {
                return false;
            }

            Point original = Location;
            Screen target = Screen.FromRectangle(Bounds);
            PrepareForScreen(target);
            Point corrected = ClampToWorkArea(
                Location, target.WorkingArea);
            if (corrected != Location)
            {
                Location = corrected;
            }

            bool changed = Location != original;
            if (changed)
            {
                ApplyLayeredImage();
                RaiseLocationCommitted();
            }
            return changed;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyLayeredImage();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyLayeredImage();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (staleTooltip != null) staleTooltip.DestroyPopupHandle();
            base.OnHandleDestroyed(e);
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (staleTooltipVisible) UpdateStaleTooltip();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (desktopMotionTimer == null || Disposing || IsDisposed)
            {
                return;
            }

            desktopMotionTimer.Stop();
            desktopMotionStopwatch.Reset();
            CompleteQuotaTransition();
            ResetDesktopMotion();
            ResetMotionDynamics(true);
            frogGlanceTime = -FrogGlanceFirstDelay;
            currentClawdAnimation = null;
            animationDisplayName = null;
            if (Visible)
            {
                UpdateAnimationScreen(Screen.FromRectangle(Bounds));
                desktopMotionStopwatch.Start();
                desktopMotionTimer.Start();
                ApplyLayeredImage();
                UpdateStaleTooltip();
            }
            else
            {
                bubbleHovered = false;
                HideStaleTooltip();
                SetCodexTps(false, null, false);
            }
        }

        protected override void OnDpiScaleChanged()
        {
            base.OnDpiScaleChanged();
            ApplyScaledClientSize();
            if (Visible)
            {
                Screen screen = Screen.FromRectangle(Bounds);
                Location = ClampToWorkArea(Location, screen.WorkingArea);
            }
            ApplyLayeredImage();
            UpdateStaleTooltip();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg == WmDisplayChange)
            {
                animationDisplayName = null;
                if (Visible)
                {
                    displayRecoveryTimer.Stop();
                    displayRecoveryTimer.Start();
                }
            }
            if (message.Msg == WmNcHitTest &&
                message.Result == new IntPtr(HtClient) &&
                IsTransparentPoint(message.LParam))
            {
                message.Result = new IntPtr(HtTransparent);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                desktopMotionTimer.Stop();
                desktopMotionTimer.Dispose();
                desktopMotionStopwatch.Stop();
                moodStopwatch.Stop();
                displayRecoveryTimer.Stop();
                displayRecoveryTimer.Dispose();
                pettingStopwatch.Stop();
                if (rigAnimation != null)
                {
                    rigAnimation.Dispose();
                    rigAnimation = null;
                }
                if (layeredSurface != null)
                {
                    layeredSurface.Dispose();
                    layeredSurface = null;
                }
                if (staleTooltip != null)
                {
                    staleTooltip.Dispose();
                    staleTooltip = null;
                }
                renderedImage = null;
                InvalidateUsageBubble();
                SetOutfit(PetHoliday.None);
                whaleImage.Dispose();
                phoebeImage.Dispose();
                chatGptImage.Dispose();
                claudeImage.Dispose();
                milkFrogImage.Dispose();
                if (clawdIdle != null) clawdIdle.Dispose();
                if (clawdWalking != null) clawdWalking.Dispose();
                if (clawdHappy != null) clawdHappy.Dispose();
                if (clawdNervous != null) clawdNervous.Dispose();
                if (clawdTyping != null) clawdTyping.Dispose();
                if (workEffectBrush != null) workEffectBrush.Dispose();
                if (workEffectPen != null) workEffectPen.Dispose();
                pettingHandImage.Dispose();
                foreach (Bitmap image in quotaValueImages)
                    if (image != null) image.Dispose();
                if (quotaValueOpacity != null) quotaValueOpacity.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Bitmap LoadPetImage(PetAppearance appearance)
        {
            string resourceName;
            switch (appearance)
            {
                case PetAppearance.ClaudeGirl:
                    resourceName = ClaudePetResourceName;
                    break;
                case PetAppearance.MilkFrog:
                    resourceName = MilkFrogPetResourceName;
                    break;
                case PetAppearance.ChatGptGirl:
                    resourceName = ChatGptPetResourceName;
                    break;
                case PetAppearance.PhoebeChibi:
                    resourceName = PhoebePetResourceName;
                    break;
                default:
                    resourceName = WhalePetResourceName;
                    break;
            }
            return LoadEmbeddedBitmap(resourceName,
                "桌宠资源未嵌入程序。请重新下载完整版本。");
        }

        private static Bitmap LoadPettingHandImage()
        {
            return LoadEmbeddedBitmap(PettingHandResourceName,
                "摸头动画资源未嵌入程序。请重新下载完整版本。");
        }

        private static Bitmap LoadEmbeddedBitmap(
            string resourceName, string missingMessage)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (System.IO.Stream stream =
                assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(missingMessage);
                }

                using (Image image = Image.FromStream(stream))
                {
                    return new Bitmap(image);
                }
            }
        }

        internal static Color CalculateArtworkAverageColor(Bitmap image)
        {
            Rectangle bounds = new Rectangle(0, 0, image.Width, image.Height);
            BitmapData data = image.LockBits(bounds, ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            long red = 0L;
            long green = 0L;
            long blue = 0L;
            long weight = 0L;
            try
            {
                byte[] row = new byte[image.Width * 4];
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride),
                        row, 0, row.Length);
                    for (int x = 0; x < row.Length; x += 4)
                    {
                        int alpha = row[x + 3];
                        blue += row[x] * alpha;
                        green += row[x + 1] * alpha;
                        red += row[x + 2] * alpha;
                        weight += alpha;
                    }
                }
            }
            finally
            {
                image.UnlockBits(data);
            }

            return weight > 0
                ? Color.FromArgb((int)(red / weight),
                    (int)(green / weight), (int)(blue / weight))
                : Color.FromArgb(128, 128, 128);
        }

        private static Color BlendColor(Color first, Color second, float amount)
        {
            return Color.FromArgb(
                (int)Math.Round(first.R + (second.R - first.R) * amount),
                (int)Math.Round(first.G + (second.G - first.G) * amount),
                (int)Math.Round(first.B + (second.B - first.B) * amount));
        }

        internal static bool IsDesktopForegroundClass(string className)
        {
            return string.Equals(className, "Progman",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "WorkerW",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "Shell_TrayWnd",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "Shell_SecondaryTrayWnd",
                    StringComparison.OrdinalIgnoreCase);
        }

        private bool IsDesktopActive()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return false;
            }
            if ((IsHandleCreated && foreground == Handle) ||
                foreground == GetDesktopWindow() || foreground == GetShellWindow())
            {
                return true;
            }

            StringBuilder className = new StringBuilder(128);
            return GetClassName(foreground, className, className.Capacity) > 0 &&
                IsDesktopForegroundClass(className.ToString());
        }

        private float ForwardSign
        {
            get { return petAppearance == PetAppearance.ClaudeGirl ? -1f : 1f; }
        }

        private void ResetMotionDynamics(bool resetBlends)
        {
            walkStartTime = -1d;
            walkStopTime = -1d;
            walkStopStrength = 0f;
            walkElapsedSeconds = 0d;
            lastLocalWalkSpeed = 0f;
            inertiaX = 0f;
            inertiaVelX = 0f;
            inertiaY = 0f;
            inertiaVelY = 0f;
            turnImpulse = 0f;
            lastGaitSpeedFactor = 1f;
            clawdTransitionKind = 0;
            clawdTransitionTime = -1d;
            if (resetBlends)
            {
                lastRenderedClawdClip = null;
                hasLastClawdBodyPosition = false;
                clawdCatchOffsetX = 0f;
                clawdCatchOffsetY = 0f;
                walkingBlend = 0f;
                workingBlend = 0f;
                nervousBlend = mood == PetMood.Nervous ? 1f : 0f;
                happyBlend = mood == PetMood.Happy ? 1f : 0f;
                previousOutputActive = outputActive;
            }
        }

        private void ResetDesktopMotion()
        {
            desktopActivity = PetActivity.Watching;
            watchingTilt = 0f;
            roamingFractionalX = 0d;
            roamingSecondsRemaining = 0d;
            roamingRestSeconds = 0d;
            if (frogGlanceTime >= 0d)
                frogGlanceTime = -FrogGlanceFirstDelay;
        }

        private void PauseRoamingForOverlay()
        {
            if (desktopActivity == PetActivity.Walking)
                TriggerWalkStop(Math.Max(walkingBlend, 0.35f));
            desktopActivity = PetActivity.Watching;
            roamingFractionalX = 0d;
            roamingSecondsRemaining = 0d;
            roamingRestSeconds = 0d;
            if (frogGlanceTime >= 0d)
                frogGlanceTime = -FrogGlanceFirstDelay;
        }

        private void TriggerWalkStart()
        {
            walkStartTime = 0d;
            walkStopTime = -1d;
            walkStopStrength = 0f;
            walkElapsedSeconds = 0d;
            inertiaVelY += petAppearance == PetAppearance.ChatGptGirl ? 0.9f : 1.3f;
            if (petAppearance == PetAppearance.Clawd)
            {
                clawdTransitionKind = 1;
                clawdTransitionTime = 0d;
            }
        }

        private void TriggerWalkStop(float strength)
        {
            float clamped = Math.Max(0f, Math.Min(1f, strength));
            if (clamped > 0.08f)
            {
                walkStartTime = -1d;
                walkStopTime = 0d;
                walkStopStrength = clamped;
                inertiaVelX += ForwardSign * (2.2f * clamped);
                float settleKick = petAppearance == PetAppearance.PhoebeChibi ? 2.6f
                    : petAppearance == PetAppearance.ChatGptGirl ? 1.1f : 1.8f;
                inertiaVelY += settleKick * clamped;
            }
            walkElapsedSeconds = 0d;
            if (petAppearance == PetAppearance.Clawd && !outputActive)
            {
                clawdTransitionKind = 2;
                clawdTransitionTime = 0d;
            }
        }

        private double CalculateGaitSpeedFactor(double timeSeconds)
        {
            double startRamp = walkElapsedSeconds < 0.18d
                ? 0.72d + 0.28d * SmoothStep((float)(walkElapsedSeconds / 0.18d))
                : 1d;
            double raw;
            switch (petAppearance)
            {
                case PetAppearance.WhaleMaid:
                    raw = 1.00d + 0.22d * Math.Sin(timeSeconds * 1.05d * Math.PI * 2d - 0.62d);
                    break;
                case PetAppearance.PhoebeChibi:
                    raw = 1.00d - 0.18d * Math.Cos(timeSeconds * 1.55d * Math.PI * 4d);
                    break;
                case PetAppearance.ChatGptGirl:
                    raw = 1.00d + 0.16d * Math.Sin(timeSeconds * 1.05d * Math.PI * 2d - 0.55d);
                    break;
                case PetAppearance.ClaudeGirl:
                    raw = 1.00d - 0.10d * Math.Cos(timeSeconds * 1.45d * Math.PI * 4d);
                    break;
                case PetAppearance.MilkFrog:
                    raw = 1.00d - 0.16d * Math.Cos(timeSeconds * 1.35d * Math.PI * 4d);
                    break;
                default:
                    raw = 1.00d + 0.07d * Math.Sin(timeSeconds * 3.125d * Math.PI * 2d);
                    break;
            }
            return Math.Max(0.65d, Math.Min(1.25d, raw * startRamp));
        }

        private static void StepDampedSpring(ref float value, ref float velocity,
            float target, float stiffness, float damping, double elapsed)
        {
            if (elapsed <= 0d) return;
            const double maxStep = 1d / 120d;
            double remaining = elapsed;
            while (remaining > 0d)
            {
                float dt = (float)(remaining > maxStep ? maxStep : remaining);
                remaining -= dt;
                float accel = (target - value) * stiffness - velocity * damping;
                velocity += accel * dt;
                value += velocity * dt;
            }
            if (Math.Abs(target - value) < 0.0005f && Math.Abs(velocity) < 0.0005f)
            {
                value = target;
                velocity = 0f;
            }
        }

        private float EvaluateWalkAnticipation()
        {
            if (walkStartTime < 0d || walkStartTime >= WalkStartDurationSeconds) return 0f;
            float u = (float)(walkStartTime / WalkStartDurationSeconds);
            return (float)Math.Sin(u * Math.PI) * (1f - 0.35f * u);
        }

        private float EvaluateWalkStop()
        {
            if (walkStopTime < 0d || walkStopTime >= WalkStopDurationSeconds) return 0f;
            float u = (float)(walkStopTime / WalkStopDurationSeconds);
            return walkStopStrength * (float)Math.Sin(u * Math.PI) * (1f - 0.45f * u);
        }

        private int EvaluateClawdBeatDesignOffsetY()
        {
            if (clawdTransitionTime < 0d || clawdTransitionTime >= ClawdTransitionDurationSeconds ||
                pettingActive || mood == PetMood.Happy)
                return 0;
            if (clawdTransitionKind == 1) return clawdTransitionTime < 0.09d ? -1 : 0;
            if (clawdTransitionKind == 2) return clawdTransitionTime < 0.08d ? 1 : 0;
            if (clawdTransitionKind == 3) return clawdTransitionTime < 0.08d ? -1 : 0;
            if (clawdTransitionKind == 4) return clawdTransitionTime < 0.07d ? 1 : 0;
            return 0;
        }

        private PetMotionDynamics BuildMotionDynamics()
        {
            PetMotionDynamics dynamics = new PetMotionDynamics();
            dynamics.WalkAnticipation = EvaluateWalkAnticipation();
            dynamics.WalkStop = EvaluateWalkStop();
            dynamics.InertiaX = inertiaX;
            dynamics.InertiaY = inertiaY;
            dynamics.TurnImpulse = turnImpulse;
            dynamics.NervousBlend = nervousBlend;
            dynamics.HappyBlend = happyBlend;
            dynamics.HappyProgress = moodAnimationProgress;
            dynamics.UseExternalBlends = true;
            return dynamics;
        }

        private void SyncClawdClip(PetGifAnimation clip)
        {
            if (clip == null || currentClawdAnimation == clip) return;
            currentClawdAnimation = clip;
            clawdAnimationStartedAt = animationSeconds;
        }

        private void AdvanceDesktopMotion()
        {
            if (!Visible)
            {
                desktopMotionTimer.Stop();
                desktopMotionStopwatch.Reset();
                return;
            }

            double elapsed = desktopMotionStopwatch.Elapsed.TotalSeconds;
            desktopMotionStopwatch.Restart();
            if (dragging) return;
            UpdateTpsPage(tpsRotationClock.ElapsedMilliseconds);
            AdvancePettingAnimation();
            AdvanceMoodAnimation();
            Point cursor = Cursor.Position;
            if (bubbleHovered &&
                ((ContextMenuStrip != null && ContextMenuStrip.Visible) ||
                 (cursor != lastBubbleHoverScreenCursor &&
                  (!Bounds.Contains(cursor) || !IsQuotaBubblePoint(PointToClient(cursor))))))
            {
                bubbleHovered = false;
                UpdateStaleTooltip();
            }
            bool paused = dragging || pettingActive || mood == PetMood.Happy ||
                Bounds.Contains(cursor) ||
                (ContextMenuStrip != null && ContextMenuStrip.Visible);
            bool anotherFormVisible = false;
            foreach (Form openForm in Application.OpenForms)
            {
                if (openForm != this && openForm.Visible)
                {
                    anotherFormVisible = true;
                    paused = true;
                    break;
                }
            }

            if (anotherFormVisible)
            {
                otherFormFrameAccumulator += elapsed;
                if (otherFormFrameAccumulator < 1d / 30d ||
                    (GetQueueStatus(QsKey | QsMouseButton | QsPaint) & 0xFFFFu) != 0)
                {
                    return;
                }
                elapsed = otherFormFrameAccumulator;
                otherFormFrameAccumulator = 0d;
            }
            else
            {
                otherFormFrameAccumulator = 0d;
                if ((GetQueueStatus(QsKey | QsMouseButton) & 0xFFFFu) != 0)
                {
                    return;
                }
            }

            Screen screen = Screen.FromRectangle(Bounds);
            UpdateAnimationScreen(screen);
            UpdateDesktopMotion(IsDesktopActive(), cursor,
                screen.WorkingArea, elapsed, paused);
        }

        private void UpdateAnimationScreen(Screen screen)
        {
            if (screen.DeviceName == animationDisplayName) return;
            animationDisplayName = screen.DeviceName;
            desktopMotionTimer.SetFramesPerSecond(
                AnimationFrameClock.GetPreferredFrameRate(screen));
        }

        private void UpdateDesktopMotion(
            bool desktopIsActive, Point cursor, Rectangle workArea,
            double elapsedSeconds, bool interactionPaused)
        {
            double elapsed = Math.Max(0d, Math.Min(0.1d, elapsedSeconds));
            float scale = Height / (float)DesignHeight;
            Point oldLocation = Location;
            PetActivity previousActivity = desktopActivity;
            bool previousFacing = facingLeft;
            float previousTilt = watchingTilt;
            bool frogGlancing = petAppearance == PetAppearance.MilkFrog &&
                frogGlanceTime >= 0d && !pettingActive && mood != PetMood.Happy;
            float targetTilt = 0f;
            bool roomToWalk = workArea.Width > Width + 16 &&
                workArea.Height >= Height + 16;

            if (outputActive != previousOutputActive)
            {
                if (petAppearance == PetAppearance.Clawd && !pettingActive && mood == PetMood.Normal)
                {
                    if (outputActive)
                    {
                        clawdTransitionKind = 3;
                        clawdTransitionTime = 0d;
                    }
                    else if (desktopActivity != PetActivity.Walking)
                    {
                        clawdTransitionKind = 4;
                        clawdTransitionTime = 0d;
                    }
                }
                previousOutputActive = outputActive;
            }

            if (!autoMoveEnabled || !desktopIsActive || outputActive ||
                interactionPaused || !roomToWalk || frogGlancing)
            {
                desktopActivity = PetActivity.Watching;
                roamingFractionalX = 0d;
                roamingSecondsRemaining = 0d;
                roamingRestSeconds = 0d;
                if (!interactionPaused && !frogGlancing)
                {
                    double horizontal = cursor.X - (Left + Width / 2d);
                    if (Math.Abs(horizontal) > 16d * scale)
                    {
                        facingLeft = horizontal < 0d;
                    }
                    targetTilt = (float)Math.Max(-2.5d,
                        Math.Min(2.5d, horizontal / Math.Max(1d, Width * 1.2d)));
                }
            }
            else
            {
                if (desktopActivity != PetActivity.Walking)
                {
                    desktopActivity = PetActivity.Resting;
                    roamingRestSeconds -= elapsed;
                    if (roamingRestSeconds <= 0d)
                    {
                        int minimumLeft = workArea.Left + 8;
                        int maximumLeft = workArea.Right - Width - 8;
                        facingLeft = Left >= maximumLeft - 8 ||
                            (Left > minimumLeft + 8 &&
                                desktopMotionRandom.Next(2) == 0);
                        roamingSecondsRemaining =
                            3d + desktopMotionRandom.NextDouble() * 3d;
                        desktopActivity = PetActivity.Walking;
                    }
                }

                if (desktopActivity == PetActivity.Walking)
                {
                    if (previousActivity != PetActivity.Walking)
                        TriggerWalkStart();
                    walkElapsedSeconds += elapsed;
                    double speedFactor = CalculateGaitSpeedFactor(animationSeconds + elapsed * 0.5d);
                    lastGaitSpeedFactor = (float)speedFactor;
                    double direction = facingLeft ? -1d : 1d;
                    roamingFractionalX += direction *
                        RoamingDesignPixelsPerSecond * speedFactor * scale * elapsed;
                    int step = (int)roamingFractionalX;
                    roamingFractionalX -= step;
                    Point requested = new Point(Left + step, Top);
                    Point bounded = ClampToWorkArea(requested, workArea);
                    Location = bounded;
                    roamingSecondsRemaining -= elapsed;
                    bool hitEdge = bounded.X != requested.X;
                    if (hitEdge || roamingSecondsRemaining <= 0d)
                    {
                        if (hitEdge)
                        {
                            facingLeft = !facingLeft;
                        }
                        desktopActivity = PetActivity.Resting;
                        roamingFractionalX = 0d;
                        roamingRestSeconds =
                            1.5d + desktopMotionRandom.NextDouble() * 2d;
                    }
                }
            }

            if (previousActivity == PetActivity.Walking && desktopActivity != PetActivity.Walking)
            {
                TriggerWalkStop(Math.Max(walkingBlend, 0.35f));
                lastGaitSpeedFactor = 1f;
            }
            if (facingLeft != previousFacing)
            {
                turnImpulse = Math.Max(-1.3f, Math.Min(1.3f, turnImpulse + ForwardSign * 0.95f));
            }

            watchingTilt += (targetTilt - watchingTilt) *
                (float)(1d - Math.Exp(-elapsed * 10d));
            if (Math.Abs(targetTilt - watchingTilt) < 0.01f)
            {
                watchingTilt = targetTilt;
            }
            animationSeconds += elapsed;
            if (walkStartTime >= 0d)
            {
                walkStartTime += elapsed;
                if (walkStartTime >= WalkStartDurationSeconds) walkStartTime = -1d;
            }
            if (walkStopTime >= 0d)
            {
                walkStopTime += elapsed;
                if (walkStopTime >= WalkStopDurationSeconds)
                {
                    walkStopTime = -1d;
                    walkStopStrength = 0f;
                }
            }
            if (clawdTransitionTime >= 0d)
            {
                clawdTransitionTime += elapsed;
                if (clawdTransitionTime >= ClawdTransitionDurationSeconds)
                {
                    clawdTransitionTime = -1d;
                    clawdTransitionKind = 0;
                }
            }

            if (petAppearance == PetAppearance.MilkFrog && !pettingActive &&
                mood != PetMood.Happy && desktopActivity != PetActivity.Walking)
            {
                double nextGlance = frogGlanceTime + elapsed;
                // Wait for walking deceleration to finish before starting a new viewer glance.
                if (frogGlanceTime < 0d && walkingBlend >= 0.15f && nextGlance >= 0d)
                    nextGlance = -0.02d;
                frogGlanceTime = nextGlance;
                if (frogGlanceTime >= FrogGlanceDuration)
                    frogGlanceTime = -(9d + desktopMotionRandom.NextDouble() * 7d);
            }
            if (quotaRefreshInProgress || antigravityRefreshInProgress)
                quotaRefreshAnimationSeconds =
                    (quotaRefreshAnimationSeconds + elapsed) % QuotaRefreshRotationSeconds;
            else
                AdvanceQuotaTransition(elapsed);

            float targetBlend = desktopActivity == PetActivity.Walking ? 1f : 0f;
            walkingBlend += (targetBlend - walkingBlend) *
                (float)(1d - Math.Exp(-elapsed * 9.5d));
            if (Math.Abs(targetBlend - walkingBlend) < 0.001f) walkingBlend = targetBlend;

            float targetWorkBlend = outputActive && !pettingActive &&
                mood == PetMood.Normal ? 1f : 0f;
            workingBlend += (targetWorkBlend - workingBlend) *
                (float)(1d - Math.Exp(-elapsed * 7d));
            if (Math.Abs(targetWorkBlend - workingBlend) < 0.001f) workingBlend = targetWorkBlend;

            float targetNervousBlend = mood == PetMood.Nervous && !pettingActive ? 1f : 0f;
            nervousBlend += (targetNervousBlend - nervousBlend) *
                (float)(1d - Math.Exp(-elapsed * 6.5d));
            if (Math.Abs(targetNervousBlend - nervousBlend) < 0.001f) nervousBlend = targetNervousBlend;

            float targetHappyBlend = mood == PetMood.Happy && !pettingActive ? 1f : 0f;
            happyBlend += (targetHappyBlend - happyBlend) *
                (float)(1d - Math.Exp(-elapsed * 8d));
            if (Math.Abs(targetHappyBlend - happyBlend) < 0.001f) happyBlend = targetHappyBlend;

            if (elapsed > 0d)
            {
                float currentLocalSpeed = desktopActivity == PetActivity.Walking ? lastGaitSpeedFactor : 0f;
                float speedDelta = currentLocalSpeed - lastLocalWalkSpeed;
                inertiaVelX -= ForwardSign * Math.Max(-0.8f, Math.Min(0.8f, speedDelta * 1.4f));
                lastLocalWalkSpeed = currentLocalSpeed;
                float targetInertiaX = -ForwardSign * 0.35f * walkingBlend * currentLocalSpeed;
                StepDampedSpring(ref inertiaX, ref inertiaVelX, targetInertiaX, 42f, 7.6f, elapsed);
                StepDampedSpring(ref inertiaY, ref inertiaVelY, 0f, 54f, 8.8f, elapsed);
                turnImpulse *= (float)Math.Exp(-elapsed * 8.5d);
                if (Math.Abs(turnImpulse) < 0.001f) turnImpulse = 0f;
                if (clawdCatchOffsetX != 0f || clawdCatchOffsetY != 0f)
                {
                    float clawdDecay = (float)Math.Exp(-elapsed * 14d);
                    clawdCatchOffsetX *= clawdDecay;
                    clawdCatchOffsetY *= clawdDecay;
                    if (Math.Abs(clawdCatchOffsetX) < 0.15f) clawdCatchOffsetX = 0f;
                    if (Math.Abs(clawdCatchOffsetY) < 0.15f) clawdCatchOffsetY = 0f;
                }
            }

            if (petAppearance == PetAppearance.Clawd && clawdIdle != null)
                SyncClawdClip(SelectClawdAnimation());

            if (Location != oldLocation || desktopActivity != previousActivity ||
                facingLeft != previousFacing ||
                Math.Abs(watchingTilt - previousTilt) > 0.01f ||
                desktopActivity == PetActivity.Walking ||
                elapsed > 0d)
            {
                ApplyLayeredImage();
            }
        }

        private void ApplyLayeredImage()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0)
            {
                return;
            }

            if (layeredSurface == null || layeredSurface.Image.Size != ClientSize)
            {
                if (layeredSurface != null) layeredSurface.Dispose();
                layeredSurface = new LayeredPetSurface(Width, Height);
                renderedImage = layeredSurface.Image;
            }
            RenderScene(layeredSurface.Graphics, Width, Height);
            layeredSurface.Graphics.Flush(FlushIntention.Sync);
            NativePoint destination = new NativePoint(Left, Top);
            NativePoint source = new NativePoint(0, 0);
            NativeSize size = new NativeSize(Width, Height);
            BlendFunction blend = new BlendFunction();
            blend.BlendOp = AcSrcOver;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = AcSrcAlpha;
            LayeredImageApplied = UpdateLayeredWindow(
                Handle, IntPtr.Zero, ref destination,
                ref size, layeredSurface.MemoryDc, ref source, 0, ref blend, UlwAlpha);
#if USAGEPEEK_QA
            if (LayeredImageApplied) presentedFrames++;
#endif
        }

#if USAGEPEEK_QA
        private Bitmap RenderImage(int width, int height)
        {
            Bitmap bitmap = new Bitmap(width, height,
                PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
                RenderScene(graphics, width, height);
            return bitmap;
        }
#endif

        private PetGifAnimation SelectClawdAnimation()
        {
            if (pettingActive) return clawdIdle;
            if (mood == PetMood.Happy) return clawdHappy;
            if (desktopActivity == PetActivity.Walking) return clawdWalking;
            if (mood == PetMood.Nervous) return clawdNervous;
            if (outputActive) return clawdTyping;
            return clawdIdle;
        }

        private void RenderScene(Graphics graphics, int width, int height)
        {
            GraphicsState sceneState = graphics.Save();
            try
            {
                graphics.CompositingMode =
                    System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                graphics.Clear(Color.Transparent);
                PetGifAnimation clip = petAppearance == PetAppearance.Clawd ? SelectClawdAnimation() : null;
                // Keep Clawd on exact integer pixel coordinates; never blur pixel blocks with subpixel shifts.
                float sceneShiftX = clip == null ? (float)roamingFractionalX : 0f;
                graphics.TranslateTransform(sceneShiftX, 0f);

                float scale = height / (float)DesignHeight;
                int petBoxSize = Math.Max(1,
                    (int)Math.Round(PetDesignHeight * scale,
                        MidpointRounding.AwayFromZero));
                double aspect = sourceContentBounds.Width /
                    (double)sourceContentBounds.Height;
                int petWidth;
                int petHeight;
                if (aspect >= 1d)
                {
                    petWidth = petBoxSize;
                    petHeight = Math.Max(1, (int)Math.Round(
                        petBoxSize / aspect,
                        MidpointRounding.AwayFromZero));
                }
                else
                {
                    petHeight = petBoxSize;
                    petWidth = Math.Max(1, (int)Math.Round(
                        petBoxSize * aspect,
                        MidpointRounding.AwayFromZero));
                }
                int petBottom = height -
                    ScaleDesign(PetHintDesignHeight, scale);
                Bitmap characterImage;
                bool mirror = MirrorArtwork;
                int clawdFrameIndex = 0;
                int clawdShiftScreenX = 0;
                int clawdShiftScreenY = 0;
                float outfitScale = 1f;
                if (clip != null)
                {
                    SyncClawdClip(clip);
                    clawdFrameIndex = pettingActive ? 0 :
                        clip.FrameIndexAt(animationSeconds - clawdAnimationStartedAt);
                    mirror = mirror != clip.FacesLeft;
                    characterImage = clip.FrameAtIndex(clawdFrameIndex, mirror);

                    float groundDesignY = DesignHeight - PetHintDesignHeight;
                    bool isHappyClip = clip == clawdHappy;
                    float horizontalMargin = isHappyClip
                        ? ClawdHappyHorizontalMarginDesign : ClawdHorizontalMarginDesign;
                    float topSafeY = isHappyClip
                        ? ClawdHappyBubbleClearanceDesignY : ClawdBubbleClearanceDesignY;
                    if (isHappyClip && outfit != null)
                    {
                        // Fit the whole jump, including its hat, at one scale for all frames.
                        float room = groundDesignY - topSafeY;
                        outfitScale = room / (room + outfit.Headroom + 2f);
                        topSafeY = groundDesignY - room * outfitScale;
                    }
                    float effectiveDesignScale = clip.ResolveDesignScale(
                        WindowDesignWidth, groundDesignY,
                        topSafeY, ClawdBottomSafeDesignY,
                        horizontalMargin);
                    float localBodyOffsetX =
                        (clip.BodyCenterXAtFrame(clawdFrameIndex) - clip.CenterX) * effectiveDesignScale;
                    float nominalBodyDesignX = WindowDesignWidth * 0.5f +
                        (mirror ? -localBodyOffsetX : localBodyOffsetX);
                    float nominalBodyBottomDesignY = groundDesignY +
                        (clip.BodyBottomYAtFrame(clawdFrameIndex) - clip.GroundY) * effectiveDesignScale;

                    if (hasLastClawdBodyPosition &&
                        (lastRenderedClawdClip != clip || lastRenderedClawdMirror != mirror))
                    {
                        if (pettingActive)
                        {
                            clawdCatchOffsetX = 0f;
                            clawdCatchOffsetY = 0f;
                        }
                        else
                        {
                            clawdCatchOffsetX = lastClawdBodyDesignX - nominalBodyDesignX;
                            clawdCatchOffsetY = lastClawdBodyBottomDesignY - nominalBodyBottomDesignY;
                        }
                    }
                    else if (pettingActive)
                    {
                        clawdCatchOffsetX = 0f;
                        clawdCatchOffsetY = 0f;
                    }

                    float minShiftX, maxShiftX, minShiftY, maxShiftY;
                    clip.GetSafeDesignShiftRange(
                        effectiveDesignScale, mirror,
                        WindowDesignWidth, groundDesignY,
                        topSafeY, ClawdBottomSafeDesignY,
                        horizontalMargin,
                        out minShiftX, out maxShiftX, out minShiftY, out maxShiftY);
                    clawdCatchOffsetX = Math.Max(minShiftX, Math.Min(maxShiftX, clawdCatchOffsetX));
                    clawdCatchOffsetY = Math.Max(minShiftY, Math.Min(maxShiftY, clawdCatchOffsetY));

                    float totalDesignShiftY = clawdCatchOffsetY +
                        (pettingActive ? 0f : EvaluateClawdBeatDesignOffsetY());
                    totalDesignShiftY = Math.Max(minShiftY, Math.Min(maxShiftY, totalDesignShiftY));

                    clawdShiftScreenX = (int)Math.Round(clawdCatchOffsetX * scale, MidpointRounding.AwayFromZero);
                    clawdShiftScreenY = (int)Math.Round(totalDesignShiftY * scale, MidpointRounding.AwayFromZero);

                    petWidth = Math.Max(1, (int)Math.Round(
                        characterImage.Width * effectiveDesignScale * scale,
                        MidpointRounding.AwayFromZero));
                    petHeight = Math.Max(1, (int)Math.Round(
                        characterImage.Height * effectiveDesignScale * scale,
                        MidpointRounding.AwayFromZero));

                    lastRenderedClawdClip = clip;
                    lastRenderedClawdMirror = mirror;
                    hasLastClawdBodyPosition = true;
                    lastClawdBodyDesignX = nominalBodyDesignX + clawdCatchOffsetX;
                    lastClawdBodyBottomDesignY = nominalBodyBottomDesignY + clawdCatchOffsetY;
                }
                else
                {
                    int textureWidth = Math.Max(64, Math.Min(512, petWidth));
                    int textureHeight = Math.Max(64, Math.Min(512, petHeight));
                    rigAnimation.ViewerGlance = FrogGlanceAmount;
                    characterImage = rigAnimation.RenderWithDynamics(textureWidth, textureHeight,
                        animationSeconds, walkingBlend, mood, pettingActive ? pettingProgress : -1f,
                        workingBlend, BuildMotionDynamics());
                }
                PettingPose pose = pettingActive
                    ? CalculatePettingPose(pettingProgress)
                    : PettingPose.Resting;
                petWidth = Math.Max(1, (int)Math.Round(
                    petWidth * pose.ScaleX,
                    MidpointRounding.AwayFromZero));
                petHeight = Math.Max(1, (int)Math.Round(
                    petHeight * pose.ScaleY,
                    MidpointRounding.AwayFromZero));
                int petLeft = clip == null ? (width - petWidth) / 2 :
                    (int)Math.Round(width * 0.5d - clip.CenterX * petWidth / (double)characterImage.Width,
                        MidpointRounding.AwayFromZero) +
                    (mirror ? -clawdShiftScreenX : clawdShiftScreenX);
                int petTop = petBottom + ScaleDesign(pose.OffsetY, scale) -
                    (clip == null ? petHeight :
                        (int)Math.Round(clip.GroundY * petHeight / (double)characterImage.Height,
                            MidpointRounding.AwayFromZero)) +
                    (clip == null ? 0 : clawdShiftScreenY);
                if (!pettingActive)
                {
                    if (petAppearance == PetAppearance.PhoebeChibi)
                    {
                        float stopSettle = EvaluateWalkStop();
                        if (walkingBlend > 0f)
                        {
                            double hopWave = Math.Sin(animationSeconds * 1.55d * Math.PI * 2d);
                            double hopLift = 2.6d * walkingBlend * (1f - stopSettle) * hopWave * hopWave;
                            petTop -= (int)Math.Round(hopLift * scale, MidpointRounding.AwayFromZero);
                        }
                        if (stopSettle > 0.001f)
                        {
                            petTop += (int)Math.Round(1.4d * stopSettle * scale, MidpointRounding.AwayFromZero);
                        }
                    }
                    else if (petAppearance == PetAppearance.ChatGptGirl && walkingBlend > 0f)
                    {
                        double glideFloat = 0.55d + 0.45d * Math.Sin(animationSeconds * 1.05d * Math.PI * 2d - 0.65d);
                        petTop -= (int)Math.Round(4.2d * walkingBlend * glideFloat * scale, MidpointRounding.AwayFromZero);
                    }
                }
                if (clip == null && mood == PetMood.Happy)
                {
                    petTop += ScaleDesign(
                        CalculateHappyBounce(moodAnimationProgress), scale);
                }
                GraphicsState characterState = graphics.Save();
                float pivotX = width / 2f;
                graphics.TranslateTransform(pivotX, petBottom);
                if (clip == null) graphics.RotateTransform(watchingTilt);
                graphics.ScaleTransform(mirror ? -1f : 1f, 1f);
                graphics.TranslateTransform(-pivotX, -petBottom);
                if (clip != null)
                {
                    graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.SmoothingMode = SmoothingMode.None;
                }
                graphics.DrawImage(characterImage,
                    new Rectangle(petLeft, petTop, petWidth, petHeight),
                    0, 0, characterImage.Width, characterImage.Height,
                    GraphicsUnit.Pixel);

                graphics.CompositingMode = CompositingMode.SourceOver;
                PointF sweatAnchor = clip == null ? MapCharacterAnchor(GetSweatSourcePoint(),
                    petLeft, petTop, petWidth, petHeight, characterImage.Size) : PointF.Empty;
                overlayAnchors[0] = sweatAnchor;
                overlayAnchors[1] = MapCharacterAnchor(clip == null ? GetHeadSourcePoint() :
                    clip.HeadAnchorAtFrame(clawdFrameIndex),
                    petLeft, petTop, petWidth, petHeight, characterImage.Size);
                if (outfit != null)
                {
                    PointF pin = clip == null ? MapCharacterAnchor(outfit.SourcePoint,
                        petLeft, petTop, petWidth, petHeight, characterImage.Size) : overlayAnchors[1];
                    outfit.Draw(graphics, pin, scale * pose.ScaleX * outfitScale, scale * pose.ScaleY * outfitScale);
                }
                using (Matrix characterTransform = graphics.Transform)
                    characterTransform.TransformPoints(overlayAnchors);
#if USAGEPEEK_QA
                currentSweatAnchor = overlayAnchors[0];
#endif
                currentHeadAnchor = overlayAnchors[1];
                if (clip == null && (mood == PetMood.Nervous ||
                    (nervousBlend > 0.02f && mood != PetMood.Happy && !pettingActive)))
                {
                    DrawNervousMood(graphics, sweatAnchor, scale,
                        mood == PetMood.Nervous ? Math.Max(0.25f, nervousBlend) : nervousBlend);
                }
                else if (clip == null && mood == PetMood.Happy)
                {
                    Rectangle artwork = rigAnimation.ArtworkBounds;
                    Rectangle petBounds = Rectangle.Round(new RectangleF(
                        petLeft + artwork.X * petWidth / (float)characterImage.Width,
                        petTop + artwork.Y * petHeight / (float)characterImage.Height,
                        artwork.Width * petWidth / (float)characterImage.Width,
                        artwork.Height * petHeight / (float)characterImage.Height));
                    DrawHappyMood(graphics, petBounds,
                        scale, moodAnimationProgress);
                }
                else if (clip == null && !pettingActive && workingBlend > 0.01f)
                {
                    PointF workAnchor = MapCharacterAnchor(GetWorkSourcePoint(),
                        petLeft, petTop, petWidth, petHeight, characterImage.Size);
                    DrawWorkEffect(graphics, workAnchor, scale);
                }
                graphics.Restore(characterState);
                graphics.CompositingMode = CompositingMode.SourceOver;
                if (pettingActive)
                {
                    float contactNudge = petAppearance == PetAppearance.Clawd
                        ? (pettingContactXRatio - 0.50f) * 6f * scale
                        : (pettingContactXRatio - 0.52f) * 8f * scale;
                    DrawPettingHand(graphics,
                        currentHeadAnchor.X - sceneShiftX + contactNudge,
                        currentHeadAnchor.Y,
                        scale, pettingProgress);
                }
                DrawPettingHint(graphics, width, height,
                    scale, GetMoodHint(), GetMoodHintColor());
                DrawCachedUsageBubble(graphics, width, scale);
            }
            finally { graphics.Restore(sceneState); }
        }

        private PointF MapCharacterAnchor(PointF originalPoint,
            int left, int top, int width, int height, Size textureSize)
        {
            PointF point = rigAnimation == null ? originalPoint : rigAnimation.MapSourcePoint(originalPoint);
            return new PointF(left + point.X * width / textureSize.Width,
                top + point.Y * height / textureSize.Height);
        }

        private PointF GetSweatSourcePoint()
        {
            // Original PNG pixels: temple points, independent of body/tail bounds.
            switch (petAppearance)
            {
                case PetAppearance.PhoebeChibi: return new PointF(345, 285);
                case PetAppearance.ChatGptGirl: return new PointF(455, 365);
                case PetAppearance.ClaudeGirl: return new PointF(444, 218);
                case PetAppearance.MilkFrog: return new PointF(570, 145);
                default: return new PointF(280, 380);
            }
        }

        private PointF GetHeadSourcePoint()
        {
            switch (petAppearance)
            {
                case PetAppearance.PhoebeChibi: return new PointF(250, 130);
                case PetAppearance.ChatGptGirl: return new PointF(556, 177);
                case PetAppearance.ClaudeGirl: return new PointF(582, 52);
                case PetAppearance.MilkFrog: return new PointF(650, 58);
                default: return new PointF(445, 150);
            }
        }

        private PointF GetWorkSourcePoint()
        {
            // The effects originate beside the pen, hands, magic, or book.
            switch (petAppearance)
            {
                case PetAppearance.PhoebeChibi: return new PointF(248, 379);
                case PetAppearance.ChatGptGirl: return new PointF(710, 665);
                case PetAppearance.ClaudeGirl: return new PointF(580, 621);
                case PetAppearance.MilkFrog: return new PointF(780, 600);
                default: return new PointF(485, 845);
            }
        }

        private void DrawWorkEffect(Graphics graphics, PointF anchor, float scale)
        {
            Color color = GetPetArtworkColor();
            bool magic = petAppearance == PetAppearance.ChatGptGirl;
            if (workEffectBrush == null)
            {
                workEffectBrush = new SolidBrush(color);
                workEffectPen = new Pen(color) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            }
            int count = magic ? 3 : 2;
            for (int index = 0; index < count; index++)
            {
                float phase = (float)((animationSeconds / 0.85d + index / (double)count) % 1d);
                float intensity = (float)Math.Sin(phase * Math.PI) * workingBlend;
                int alpha = (int)(235f * intensity);
                if (alpha < 2) continue;
                Color light = Color.FromArgb(alpha, BlendColor(color, Color.White, 0.45f));
                float x = anchor.X + (index == 0 ? -1f : 1f) * (7f + phase * 12f) * scale;
                float y = anchor.Y - (6f + phase * 24f) * scale;
                float size = Math.Max(1f, (2f + 3f * intensity) * scale);
                workEffectBrush.Color = light;
                workEffectPen.Color = light;
                workEffectPen.Width = Math.Max(1f, 1.4f * scale);
                switch (petAppearance)
                {
                    case PetAppearance.ChatGptGirl:
                        graphics.DrawLine(workEffectPen, x - size, y, x + size, y);
                        graphics.DrawLine(workEffectPen, x, y - size, x, y + size);
                        break;
                    case PetAppearance.ClaudeGirl:
                        graphics.DrawArc(workEffectPen, x - size, y - size,
                            size * 2.7f, size * 2f, 220f, 105f);
                        break;
                    case PetAppearance.PhoebeChibi:
                        graphics.FillRectangle(workEffectBrush, x, y, size, size);
                        break;
                    case PetAppearance.MilkFrog:
                        graphics.DrawEllipse(workEffectPen, x, y, size, size);
                        break;
                    default:
                        graphics.DrawLine(workEffectPen, x, y, x + size, y - size / 2f);
                        break;
                }
            }
        }

        private void InvalidateUsageBubble()
        {
            if (usageBubbleImage == null) return;
            usageBubbleImage.Dispose();
            usageBubbleImage = null;
        }

        private void DrawCachedUsageBubble(Graphics graphics, int width, float scale)
        {
            int bubbleHeight = Math.Max(1, ScaleDesign(90, scale));
            if (usageBubbleImage == null || usageBubbleImage.Width != width ||
                usageBubbleImage.Height != bubbleHeight)
            {
                InvalidateUsageBubble();
                usageBubbleImage = new Bitmap(width, bubbleHeight, PixelFormat.Format32bppPArgb);
                using (Graphics bubbleGraphics = Graphics.FromImage(usageBubbleImage))
                {
                    bubbleGraphics.SmoothingMode = SmoothingMode.HighQuality;
                    bubbleGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    bubbleGraphics.CompositingQuality = CompositingQuality.HighQuality;
                    bubbleGraphics.Clear(Color.Transparent);
                    DrawUsageBubble(bubbleGraphics, width, scale);
                }
            }
            graphics.DrawImageUnscaled(usageBubbleImage, 0, 0);
            Rectangle circle = GetQuotaCircleBounds(width, scale);
            // Resting and moving values share a composition path. Only the
            // small indicators are redrawn; dates, artwork colors and text stay cached.
            DrawQuotaIndicators(graphics, circle, circle.Width / 52f);
        }

        private static Rectangle GetQuotaCircleBounds(int width, float scale)
        {
            Rectangle capsule = GetQuotaCapsuleBounds(width, scale);
            int diameter = Math.Max(1, ScaleDesign(44, scale));
            return new Rectangle(capsule.Right - ScaleDesign(4, scale) - diameter,
                ScaleDesign(22, scale), diameter, diameter);
        }

        private static Rectangle GetQuotaCapsuleBounds(int width, float scale)
        {
            int capsuleWidth = Math.Max(1, ScaleDesign(156, scale));
            return new Rectangle((width - capsuleWidth) / 2,
                ScaleDesign(18, scale), capsuleWidth, ScaleDesign(52, scale));
        }

        private static PettingPose CalculatePettingPose(float progress)
        {
            float press, rebound;
            PetRigAnimation.EvaluatePettingEnvelope(progress, out press, out rebound);
            float scaleX = 1f + press * 0.055f - rebound * 0.010f;
            float scaleY = 1f - press * 0.100f + rebound * 0.025f;
            int offsetY = (int)Math.Round(press * 2f - rebound * 3f, MidpointRounding.AwayFromZero);
            return new PettingPose(scaleX, scaleY, offsetY);
        }

        private static float SmoothStep(float value)
        {
            float clamped = Math.Max(0f, Math.Min(1f, value));
            return clamped * clamped * (3f - (2f * clamped));
        }

        private static int CalculateHappyBounce(float progress)
        {
            float clamped = Math.Max(0f, Math.Min(1f, progress));
            float fade = clamped < 0.06f
                ? SmoothStep(clamped / 0.06f)
                : clamped > 0.84f
                ? 1f - SmoothStep((clamped - 0.84f) / 0.16f)
                : 1f;
            float wave = (float)Math.Sin(clamped * Math.PI * 12d);
            return (int)Math.Round(-3.5f * fade * wave * wave,
                MidpointRounding.AwayFromZero);
        }

        private void DrawPettingHand(
            Graphics graphics,
            float contactX,
            float contactY,
            float scale,
            float progress)
        {
            float opacity;
            if (progress < 0.08f)
            {
                opacity = SmoothStep(progress / 0.08f);
            }
            else if (progress < 0.88f)
            {
                opacity = 1f;
            }
            else if (progress < 1f)
            {
                opacity = 1f - SmoothStep((progress - 0.88f) / 0.12f);
            }
            else
            {
                return;
            }

            float contactAmount = PetRigAnimation.EvaluatePettingContact(progress);
            float verticalOffset = -14f * (1f - contactAmount);

            int alpha = Math.Max(0, Math.Min(255,
                (int)Math.Round(255f * opacity,
                    MidpointRounding.AwayFromZero)));
            if (alpha == 0)
            {
                return;
            }

            bool isClawd = petAppearance == PetAppearance.Clawd;
            int handDesignWidth = isClawd ? 152 : 196;
            float contactOffsetXRatio = isClawd ? 0.66f : 0.70f;
            float contactOffsetYRatio = isClawd ? 0.91f : 0.82f;
            int handWidth = Math.Max(1, ScaleDesign(handDesignWidth, scale));
            int handHeight = Math.Max(1, (int)Math.Round(
                handWidth * PettingHandContentBounds.Height /
                    (double)PettingHandContentBounds.Width,
                MidpointRounding.AwayFromZero));
            int handLeft = (int)Math.Round(
                contactX - (handWidth * contactOffsetXRatio),
                MidpointRounding.AwayFromZero);
            int handTop = (int)Math.Round(
                contactY - (handHeight * contactOffsetYRatio) +
                    (verticalOffset * scale),
                MidpointRounding.AwayFromZero);
            Rectangle destination = new Rectangle(
                handLeft, handTop, handWidth, handHeight);

            ColorMatrix opacityMatrix = new ColorMatrix(new[]
            {
                new[] { 1f, 0f, 0f, 0f, 0f },
                new[] { 0f, 1f, 0f, 0f, 0f },
                new[] { 0f, 0f, 1f, 0f, 0f },
                new[] { 0f, 0f, 0f, alpha / 255f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f }
            });
            using (ImageAttributes attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(opacityMatrix,
                    ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                graphics.DrawImage(pettingHandImage, destination,
                    PettingHandContentBounds.X,
                    PettingHandContentBounds.Y,
                    PettingHandContentBounds.Width,
                    PettingHandContentBounds.Height,
                    GraphicsUnit.Pixel, attributes);
            }
        }

        private void DrawNervousMood(
            Graphics graphics, PointF anchor, float scale, float intensity)
        {
            float clamped = Math.Max(0f, Math.Min(1f, intensity));
            if (clamped <= 0.01f) return;
            float centerX = anchor.X;
            float width = Math.Max(4f, 12f * scale);
            float height = Math.Max(6f, 18f * scale);
            float top = anchor.Y - height * 0.5f;
            float outward = petAppearance == PetAppearance.PhoebeChibi ? 1f : -1f;

            DrawSweatDrop(graphics, centerX, top,
                width, height, (int)Math.Round(235f * clamped));
            if (GetHighestUsedPercent() >= 95)
            {
                DrawSweatDrop(graphics,
                    centerX + (outward * 10f * scale),
                    top + (13f * scale),
                    Math.Max(3f, 7f * scale),
                    Math.Max(4f, 10f * scale), (int)Math.Round(210f * clamped));
            }

            using (Pen stress = new Pen(
                Color.FromArgb((int)Math.Round(225f * clamped), 251, 113, 133),
                Math.Max(1f, 1.4f * scale)))
            {
                stress.StartCap = LineCap.Round;
                stress.EndCap = LineCap.Round;
                graphics.DrawLine(stress,
                    centerX + (outward * 10f * scale), top - (3f * scale),
                    centerX + (outward * 14f * scale), top - (8f * scale));
                graphics.DrawLine(stress,
                    centerX + (outward * 4f * scale), top - (6f * scale),
                    centerX + (outward * 5f * scale), top - (12f * scale));
            }
        }

        private static void DrawSweatDrop(
            Graphics graphics,
            float centerX,
            float top,
            float width,
            float height,
            int alpha)
        {
            float left = centerX - (width / 2f);
            float right = centerX + (width / 2f);
            float bottom = top + height;
            using (GraphicsPath path = new GraphicsPath())
            using (SolidBrush fill = new SolidBrush(
                Color.FromArgb(alpha, 91, 220, 255)))
            using (Pen outline = new Pen(
                Color.FromArgb(alpha, 18, 48, 74),
                Math.Max(1f, width / 10f)))
            using (SolidBrush shine = new SolidBrush(
                Color.FromArgb(Math.Min(255, alpha), 244, 253, 255)))
            {
                path.StartFigure();
                path.AddBezier(centerX, top,
                    right, top + height * 0.42f,
                    right, bottom - height * 0.12f,
                    centerX, bottom);
                path.AddBezier(centerX, bottom,
                    left, bottom - height * 0.12f,
                    left, top + height * 0.42f,
                    centerX, top);
                path.CloseFigure();
                graphics.FillPath(fill, path);
                graphics.DrawPath(outline, path);
                graphics.FillEllipse(shine,
                    left + width * 0.28f,
                    top + height * 0.34f,
                    Math.Max(1f, width * 0.18f),
                    Math.Max(1f, height * 0.18f));
            }
        }

        private void DrawHappyMood(
            Graphics graphics,
            Rectangle petBounds,
            float scale,
            float progress)
        {
            float clamped = Math.Max(0f, Math.Min(1f, progress));
            float opacity;
            if (clamped < 0.08f)
            {
                opacity = SmoothStep(clamped / 0.08f);
            }
            else if (clamped > 0.84f)
            {
                opacity = 1f - SmoothStep((clamped - 0.84f) / 0.16f);
            }
            else
            {
                opacity = 1f;
            }

            int alpha = Math.Max(0, Math.Min(255,
                (int)Math.Round(255f * opacity,
                    MidpointRounding.AwayFromZero)));
            if (alpha == 0)
            {
                return;
            }

            bool whale = petAppearance == PetAppearance.WhaleMaid;
            float bob = (float)Math.Sin(clamped * Math.PI * 8d) *
                3f * scale;
            float heartX = petBounds.Left + petBounds.Width *
                (whale ? 0.17f : 0.16f);
            float heartY = petBounds.Top + petBounds.Height *
                (whale ? 0.34f : 0.31f) + bob;
            float largeStarX = petBounds.Left + petBounds.Width *
                (whale ? 0.78f : 0.88f);
            float largeStarY = petBounds.Top + petBounds.Height *
                (whale ? 0.22f : 0.25f) - bob;
            float smallStarX = petBounds.Left + petBounds.Width *
                (whale ? 0.73f : 0.82f);
            float smallStarY = petBounds.Top + petBounds.Height *
                (whale ? 0.48f : 0.49f) + (bob * 0.5f);

            DrawHeart(graphics, heartX, heartY,
                Math.Max(6f, 15f * scale), alpha);
            DrawSparkle(graphics, largeStarX, largeStarY,
                Math.Max(4f, 8f * scale), alpha);
            DrawSparkle(graphics, smallStarX, smallStarY,
                Math.Max(3f, 5f * scale),
                Math.Max(0, alpha - 24));
        }

        private static void DrawHeart(
            Graphics graphics,
            float centerX,
            float centerY,
            float size,
            int alpha)
        {
            float left = centerX - (size / 2f);
            float top = centerY - (size / 2f);
            using (GraphicsPath path = new GraphicsPath())
            using (SolidBrush fill = new SolidBrush(
                Color.FromArgb(alpha, 255, 107, 145)))
            using (Pen outline = new Pen(
                Color.FromArgb(alpha, 91, 36, 64),
                Math.Max(1f, size / 12f)))
            {
                path.StartFigure();
                path.AddBezier(centerX, top + size * 0.28f,
                    left + size * 0.12f, top - size * 0.02f,
                    left - size * 0.04f, top + size * 0.42f,
                    centerX, top + size);
                path.AddBezier(centerX, top + size,
                    left + size * 1.04f, top + size * 0.42f,
                    left + size * 0.88f, top - size * 0.02f,
                    centerX, top + size * 0.28f);
                path.CloseFigure();
                graphics.FillPath(fill, path);
                graphics.DrawPath(outline, path);
            }
        }

        private static void DrawSparkle(
            Graphics graphics,
            float centerX,
            float centerY,
            float radius,
            int alpha)
        {
            float inner = radius * 0.24f;
            PointF[] points =
            {
                new PointF(centerX, centerY - radius),
                new PointF(centerX + inner, centerY - inner),
                new PointF(centerX + radius, centerY),
                new PointF(centerX + inner, centerY + inner),
                new PointF(centerX, centerY + radius),
                new PointF(centerX - inner, centerY + inner),
                new PointF(centerX - radius, centerY),
                new PointF(centerX - inner, centerY - inner)
            };
            using (SolidBrush fill = new SolidBrush(
                Color.FromArgb(alpha, 255, 212, 90)))
            using (Pen outline = new Pen(
                Color.FromArgb(alpha, 107, 75, 19),
                Math.Max(1f, radius / 7f)))
            {
                graphics.FillPolygon(fill, points);
                graphics.DrawPolygon(outline, points);
            }
        }

        private static void DrawPettingHint(
            Graphics graphics, int width, int height, float scale,
            string hint, Color hintColor)
        {
            if (string.IsNullOrEmpty(hint))
            {
                return;
            }

            float fontSize = Math.Max(6f, 9f * scale);
            float top = height - ScaleDesign(18, scale);
            float hintHeight = Math.Max(8f, ScaleDesign(16, scale));
            using (Font font = new Font("Microsoft YaHei UI", fontSize,
                FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush shadow = new SolidBrush(
                Color.FromArgb(180, 4, 10, 18)))
            using (SolidBrush foreground = new SolidBrush(
                Color.FromArgb(225, hintColor)))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                RectangleF area = new RectangleF(
                    0, top, width, hintHeight);
                RectangleF shadowArea = area;
                shadowArea.Y += Math.Max(1f, scale);
                graphics.DrawString(hint, font, shadow, shadowArea, format);
                graphics.DrawString(hint, font, foreground, area, format);
            }
        }

        private void DrawUsageBubble(
            Graphics graphics, int width, float scale)
        {
            Color average = GetPetArtworkColor();
            graphics.TextRenderingHint =
                System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Rectangle circle = GetQuotaCircleBounds(width, scale);
            Rectangle capsule = GetQuotaCapsuleBounds(width, scale);
            Rectangle pill = new Rectangle(capsule.Left, capsule.Top,
                circle.Left - capsule.Left, capsule.Height);
            bool totalTps = combinedTpsMode && visibleTpsText != null;
            bool single = VisibleSingleQuotaWindow;
            string shortLabel = visibleAntigravityQuota == null ? shortQuotaLabel : "5h";
            string weeklyLabel = visibleAntigravityQuota == null ? secondaryQuotaLabel : "7d";
            float indicatorScale = circle.Width / 52f;
            Color pillColor = BlendColor(average, Color.FromArgb(28, 33, 52), 0.55f);
            if (outfit != null) pillColor = BlendColor(pillColor, outfit.Tint, .44f);
            Color circleColor = BlendColor(average, Color.White, 0.9f);

            GraphicsState state = graphics.Save();
            using (GraphicsPath path = RoundedRectangle(capsule, capsule.Height / 2))
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(35, 0, 0, 0)))
            using (SolidBrush fill = new SolidBrush(pillColor))
            using (SolidBrush circleFill = new SolidBrush(circleColor))
            using (Pen edge = new Pen(Color.FromArgb(40, Color.White),
                Math.Max(0.5f, scale)))
            {
                graphics.TranslateTransform(0, Math.Max(1f, 2f * scale));
                graphics.FillPath(shadow, path);
                graphics.Restore(state);
                graphics.FillPath(fill, path);
                graphics.DrawPath(edge, path);
                if (!totalTps) graphics.FillEllipse(circleFill, circle);
            }

            if (outfit != null) outfit.DrawBubbleAccent(graphics, capsule, scale);
            if (totalTps)
            {
                DrawTpsPage(graphics, capsule, pillColor, scale);
                return;
            }

            if (VisibleWeeklyUsedPercent == 100)
                DrawExhaustedQuotaRing(graphics, circle, indicatorScale);

            if (visibleTpsText != null)
            {
                DrawTpsPage(graphics, pill, pillColor, scale);
            }
            else DrawQuotaDates(graphics, pill, pillColor, scale);

#if USAGEPEEK_QA
            if (weeklyWatermarkVisible && !VisibleQuotaRefreshInProgress)
#else
            if (!VisibleQuotaRefreshInProgress)
#endif
            {
                GraphicsState watermarkState = graphics.Save();
                using (GraphicsPath clip = new GraphicsPath())
                using (Font watermarkFont = new Font("Segoe UI",
                    Math.Max(6f, 29f * indicatorScale), FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush watermark = new SolidBrush(Color.FromArgb(80, 105, 109, 120)))
                using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
                {
                    clip.AddEllipse(circle.Left + 7f * indicatorScale, circle.Top + 7f * indicatorScale,
                        circle.Width - 14f * indicatorScale, circle.Height - 14f * indicatorScale);
                    graphics.SetClip(clip, CombineMode.Intersect);
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    format.FormatFlags = StringFormatFlags.NoWrap;
                    graphics.DrawString(weeklyLabel, watermarkFont, watermark,
                        new RectangleF(circle.Left, circle.Top + 2f * indicatorScale,
                            circle.Width, circle.Height), format);
                }
                graphics.Restore(watermarkState);
            }

            if (!single)
            using (Font captionFont = new Font("Segoe UI",
                Math.Max(3.5f, 7.8f * indicatorScale), FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush captionBrush = new SolidBrush(Color.FromArgb(34, 38, 54)))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags = StringFormatFlags.NoWrap;
                graphics.DrawString(shortLabel + " " +
                    FormatPercent(GetDisplayedPercent(VisiblePrimaryUsedPercent)), captionFont, captionBrush,
                    new RectangleF(circle.Left + 5f * indicatorScale, circle.Top + 2f * indicatorScale,
                        circle.Width - 10f * indicatorScale, 12f * indicatorScale), format);
            }
        }

        private Color GetPetArtworkColor()
        {
            switch (petAppearance)
            {
                case PetAppearance.Clawd: return clawdAverageColor;
                case PetAppearance.ClaudeGirl: return claudeAverageColor;
                case PetAppearance.MilkFrog: return milkFrogAverageColor;
                case PetAppearance.ChatGptGirl: return chatGptAverageColor;
                case PetAppearance.PhoebeChibi: return phoebeAverageColor;
                default: return whaleAverageColor;
            }
        }

        private void DrawTpsPage(Graphics graphics, Rectangle pill, Color pillColor, float scale)
        {
            float padding = 8f * scale;
            float contentWidth = Math.Max(1f, pill.Width - 2f * padding);
            using (Font valueFont = new Font("Segoe UI", 15f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font captionFont = new Font("Microsoft YaHei UI", 9f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush valueBrush = new SolidBrush(Color.FromArgb(248, 249, 252)))
            using (SolidBrush captionBrush = new SolidBrush(BlendColor(pillColor, Color.White, 0.78f)))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags |= StringFormatFlags.NoWrap;
                float valueHeight = 20f * scale;
                float captionHeight = 13f * scale;
                float top = pill.Top + (pill.Height - valueHeight - captionHeight) / 2f;
                graphics.DrawString(visibleTpsText, valueFont, valueBrush,
                    new RectangleF(pill.Left + padding, top, contentWidth, valueHeight), format);
                graphics.DrawString(visibleTpsCaption, captionFont, captionBrush,
                    new RectangleF(pill.Left + padding, top + valueHeight, contentWidth, captionHeight), format);
            }
        }

        private void DrawQuotaDates(Graphics graphics, Rectangle pill, Color pillColor, float scale)
        {
            UsageSnapshot provider = visibleAntigravityQuota;
            bool single = VisibleSingleQuotaWindow;
            string providerName = provider == null ? "Codex" :
                provider == geminiQuota ? "AGY · Gemini" : "AGY · CG";
            string shortLabel = provider == null ? shortQuotaLabel : "5h";
            string weeklyLabel = provider == null ? secondaryQuotaLabel : "7d";
            using (Font providerFont = new Font("Segoe UI", Math.Max(4f, 8.6f * scale),
                FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font labelFont = new Font("Segoe UI",
                Math.Max(4.5f, 10.5f * scale), FontStyle.Bold,
                GraphicsUnit.Pixel))
            using (Font dateFont = new Font("Segoe UI",
                Math.Max(4f, 10.5f * scale), FontStyle.Regular,
                GraphicsUnit.Pixel))
            using (SolidBrush labelBrush = new SolidBrush(Color.FromArgb(248, 249, 252)))
            using (SolidBrush dateBrush = new SolidBrush(BlendColor(pillColor,
                Color.White, 0.78f)))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags |= StringFormatFlags.NoWrap;
                string primaryDate = FormatResetDate(provider == null ? primaryResetsAtUtc : ReadResetAt(provider.Primary));
                string weeklyDate = FormatResetDate(provider == null ? secondaryResetsAtUtc : ReadResetAt(provider.Secondary));
                float labelWidth = graphics.MeasureString(weeklyLabel,
                    labelFont, int.MaxValue, format).Width;
                float dateWidth = graphics.MeasureString(weeklyDate,
                    dateFont, int.MaxValue, format).Width;
                if (!single)
                {
                    labelWidth = Math.Max(labelWidth, graphics.MeasureString(
                        shortLabel, labelFont, int.MaxValue, format).Width);
                    dateWidth = Math.Max(dateWidth, graphics.MeasureString(
                        primaryDate, dateFont, int.MaxValue, format).Width);
                }
                float columnGap = 8f * scale;
                float textLeft =
                    (pill.Width - labelWidth - columnGap - dateWidth) / 2f;
                float dateLeft = textLeft + labelWidth + columnGap;
                float rowHeight = Math.Max(labelFont.GetHeight(graphics), dateFont.GetHeight(graphics));
                float rowSpacing = 3f * scale;
                float headerHeight = 11f * scale;
                float blockHeight = headerHeight + (single ? rowHeight : rowHeight * 2f + rowSpacing);
                float firstRowTop = (pill.Height - blockHeight) / 2f;
                using (Bitmap textImage = new Bitmap(pill.Width, pill.Height,
                    PixelFormat.Format32bppPArgb))
                {
                    textImage.SetResolution(graphics.DpiX, graphics.DpiY);
                    using (Graphics textGraphics = Graphics.FromImage(textImage))
                    {
                        textGraphics.TextRenderingHint = graphics.TextRenderingHint;
                        textGraphics.CompositingQuality = graphics.CompositingQuality;
                        textGraphics.PixelOffsetMode = graphics.PixelOffsetMode;
                        format.Alignment = StringAlignment.Center;
                        textGraphics.DrawString(providerName, providerFont, dateBrush,
                            new RectangleF(0, firstRowTop, pill.Width, headerHeight), format);
                        format.Alignment = StringAlignment.Near;
                        firstRowTop += headerHeight;
                        if (!single)
                        {
                            textGraphics.DrawString(shortLabel, labelFont, labelBrush,
                                new RectangleF(textLeft, firstRowTop, labelWidth, rowHeight), format);
                            textGraphics.DrawString(primaryDate, dateFont, dateBrush,
                                new RectangleF(dateLeft, firstRowTop, dateWidth, rowHeight), format);
                        }
                        float weeklyRowTop = single ? firstRowTop : firstRowTop + rowHeight + rowSpacing;
                        textGraphics.DrawString(weeklyLabel, labelFont, labelBrush,
                            new RectangleF(textLeft, weeklyRowTop, labelWidth, rowHeight), format);
                        textGraphics.DrawString(weeklyDate, dateFont, dateBrush,
                            new RectangleF(dateLeft, weeklyRowTop, dateWidth, rowHeight), format);
                    }
                    // Grid-fitted glyph advances can differ from MeasureString.
                    // Center their visible ink once when building the cached HUD.
                    Rectangle ink = FindVisibleTextBounds(textImage);
                    if (!ink.IsEmpty)
                    {
                        int textX = (int)Math.Round(pill.Left +
                            (pill.Width - ink.Width) / 2f - ink.Left);
                        int textY = (int)Math.Round(pill.Top +
                            (pill.Height - ink.Height) / 2f - ink.Top);
                        graphics.DrawImageUnscaled(textImage, textX, textY);
                    }
                }
            }

        }

        private int? VisiblePrimaryUsedPercent
        {
            get { return visibleAntigravityQuota == null ? primaryUsedPercent : ReadUsedPercent(visibleAntigravityQuota.Primary); }
        }

        private int? VisibleWeeklyUsedPercent
        {
            get { return visibleAntigravityQuota == null ? secondaryUsedPercent : ReadUsedPercent(visibleAntigravityQuota.Secondary); }
        }

        private bool VisibleSingleQuotaWindow
        {
            get { return visibleAntigravityQuota == null ? singleQuotaWindow : visibleAntigravityQuota.Primary == null; }
        }

        private bool VisibleQuotaRefreshInProgress
        {
            get { return visibleAntigravityQuota == null ? quotaRefreshInProgress : antigravityRefreshInProgress; }
        }

        private static Rectangle FindVisibleTextBounds(Bitmap image)
        {
            Rectangle imageBounds = new Rectangle(Point.Empty, image.Size);
            BitmapData data = image.LockBits(imageBounds, ImageLockMode.ReadOnly,
                PixelFormat.Format32bppPArgb);
            int left = image.Width;
            int top = image.Height;
            int right = -1;
            int bottom = -1;
            try
            {
                byte[] row = new byte[Math.Abs(data.Stride)];
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                    for (int x = 0; x < image.Width; x++)
                    {
                        if (row[x * 4 + 3] < 64) continue;
                        left = Math.Min(left, x);
                        top = Math.Min(top, y);
                        right = Math.Max(right, x);
                        bottom = Math.Max(bottom, y);
                    }
                }
            }
            finally { image.UnlockBits(data); }
            return right < left ? Rectangle.Empty :
                Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }

        private static RectangleF GetQuotaArcBounds(Rectangle circle, float scale, float stroke)
        {
            float inset = stroke / 2f + Math.Max(1f, scale);
            return new RectangleF(circle.Left + inset, circle.Top + inset,
                circle.Width - 2f * inset, circle.Height - 2f * inset);
        }

        private static void DrawExhaustedQuotaRing(Graphics graphics, Rectangle circle, float scale)
        {
            float stroke = Math.Max(1.2f, 3f * scale);
            RectangleF arc = GetQuotaArcBounds(circle, scale, stroke);
            float centerX = arc.Left + arc.Width / 2f;
            float centerY = arc.Top + arc.Height / 2f;
            float diagonalX = arc.Width * 0.3535534f;
            float diagonalY = arc.Height * 0.3535534f;
            using (Pen pen = new Pen(Color.FromArgb(225, 69, 80), stroke))
            {
                graphics.DrawEllipse(pen, arc);
                pen.Color = Color.FromArgb(190, pen.Color);
                pen.StartCap = pen.EndCap = LineCap.Round;
                graphics.DrawLine(pen, centerX - diagonalX, centerY + diagonalY,
                    centerX + diagonalX, centerY - diagonalY);
            }
        }

        private void DrawQuotaIndicators(Graphics graphics, Rectangle circle, float scale)
        {
            if (combinedTpsMode && visibleTpsText != null) return;
            float stroke = Math.Max(1.2f, 3f * scale);
            RectangleF arc = GetQuotaArcBounds(circle, scale, stroke);
            if (arc.Width <= 0f || arc.Height <= 0f) return;
            bool antigravity = visibleAntigravityQuota != null;
            bool single = VisibleSingleQuotaWindow;
            GraphicsState state = graphics.Save();
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color average = GetPetArtworkColor();
            Color circleColor = BlendColor(average, Color.White, 0.9f);
            Color accent = BlendColor(average, Color.FromArgb(28, 33, 52), 0.2f);
            if (VisibleWeeklyUsedPercent != 100)
            using (Pen track = new Pen(BlendColor(circleColor, accent, 0.18f), stroke))
            using (Pen progress = new Pen(accent, stroke))
            {
                track.StartCap = track.EndCap = LineCap.Round;
                progress.StartCap = progress.EndCap = LineCap.Round;
                // A single weekly window needs no caption or top gap.
                float startAngle = single ? -90f : -48f;
                float totalSweep = single ? 360f : 276f;
                if (single) graphics.DrawEllipse(track, arc);
                else graphics.DrawArc(track, arc, startAngle, totalSweep);
                float? percent = antigravity ? GetDisplayedPercent(single ? VisibleWeeklyUsedPercent : VisiblePrimaryUsedPercent) : AnimatedArcPercent;
                if (percent.HasValue && percent.Value > 0f)
                {
                    // GDI+ may report OutOfMemory on a round-capped arc whose endpoints
                    // almost coincide during easing. Snap only the subpixel ends of the stroke.
                    const float minArcPixels = 0.25f;
                    float pixelsPerDegree = (float)Math.PI * arc.Width / 360f;
                    float sweep = percent.Value / 100f * totalSweep;
                    if (single && (totalSweep - sweep) * pixelsPerDegree < minArcPixels)
                        graphics.DrawEllipse(progress, arc);
                    else if (sweep * pixelsPerDegree >= minArcPixels)
                    {
                        float progressStart = usageDisplayMode == PetUsageDisplayMode.Remaining
                            ? startAngle
                            : startAngle + totalSweep - sweep;
                        graphics.DrawArc(progress, arc, progressStart, sweep);
                    }
                }
            }

            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddEllipse(circle.Left + 7f * scale, circle.Top + 7f * scale,
                    circle.Width - 14f * scale, circle.Height - 14f * scale);
                graphics.SetClip(clip, CombineMode.Intersect);
            }
            if (VisibleQuotaRefreshInProgress)
            {
                DrawRefreshIndicator(graphics, circle, scale, accent);
                graphics.Restore(state);
                return;
            }
            string value = FormatPercent(GetDisplayedPercent(VisibleWeeklyUsedPercent));
            float offset = 0f;
            float opacity = 1f;
            int imageSlot = 0;
            if (!antigravity && quotaWeeklyAnimating)
            {
                int direction = Math.Sign(quotaWeeklyToPercent.Value - quotaWeeklyFromPercent.Value);
                if (quotaTransitionSeconds >= QuotaWeeklyArrowStartSeconds &&
                    quotaTransitionSeconds < QuotaWeeklyArrowEndSeconds)
                {
                    float fade = (float)Math.Min(1d, Math.Min(
                        (quotaTransitionSeconds - QuotaWeeklyArrowStartSeconds) / QuotaWeeklyArrowFadeSeconds,
                        (QuotaWeeklyArrowEndSeconds - quotaTransitionSeconds) / QuotaWeeklyArrowFadeSeconds));
                    DrawQuotaChangeArrow(graphics, circle, scale, direction, fade);
                    graphics.Restore(state);
                    return;
                }
                bool entering = quotaTransitionSeconds >= QuotaWeeklyArrowEndSeconds;
                imageSlot = entering ? 1 : 0;
                double progress = entering ? (quotaTransitionSeconds - QuotaWeeklyArrowEndSeconds) /
                    (QuotaWeeklyDurationSeconds - QuotaWeeklyArrowEndSeconds)
                    : quotaTransitionSeconds / QuotaWeeklyArrowStartSeconds;
                progress = Math.Max(0d, Math.Min(1d, progress));
                float eased = (float)(progress * progress * (3d - 2d * progress));
                value = FormatPercent(entering ? quotaWeeklyToPercent : quotaWeeklyFromPercent);
                offset = direction * (entering ? 1f - eased : -eased) * 20f * scale;
                opacity = entering ? eased : 1f - eased;
            }
            Bitmap valueImage = GetQuotaValueImage(value, circle.Size, scale, imageSlot);
            graphics.TranslateTransform(circle.Left, circle.Top + offset);
            if (opacity >= 1f)
                graphics.DrawImageUnscaled(valueImage, 0, 0);
            else
            {
                if (quotaValueOpacity == null) quotaValueOpacity = new ImageAttributes();
                quotaValueColorMatrix.Matrix33 = opacity;
                quotaValueOpacity.SetColorMatrix(quotaValueColorMatrix);
                graphics.DrawImage(valueImage, new Rectangle(Point.Empty, valueImage.Size),
                    0, 0, valueImage.Width, valueImage.Height, GraphicsUnit.Pixel, quotaValueOpacity);
            }
            graphics.Restore(state);
        }

        private void DrawRefreshIndicator(Graphics graphics, Rectangle circle,
            float scale, Color color)
        {
            float centerX = circle.Left + circle.Width / 2f;
            float centerY = circle.Top + circle.Height / 2f;
            float radius = 12f * scale;
            RectangleF arc = new RectangleF(centerX - radius, centerY - radius,
                radius * 2f, radius * 2f);
            float rotation = (float)(quotaRefreshAnimationSeconds / QuotaRefreshRotationSeconds * 360d);
            using (Pen pen = new Pen(color, Math.Max(1.1f, 2.4f * scale)))
            using (SolidBrush brush = new SolidBrush(color))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                for (int index = 0; index < 2; index++)
                {
                    float start = rotation - 90f + index * 180f;
                    graphics.DrawArc(pen, arc, start, 113f);
                    double angle = (start + 125f) * Math.PI / 180d;
                    float normalX = (float)Math.Cos(angle);
                    float normalY = (float)Math.Sin(angle);
                    float tangentX = -normalY;
                    float tangentY = normalX;
                    PointF tip = new PointF(centerX + radius * normalX, centerY + radius * normalY);
                    PointF tail = new PointF(tip.X - tangentX * 4.8f * scale,
                        tip.Y - tangentY * 4.8f * scale);
                    graphics.FillPolygon(brush, new PointF[] {
                        tip,
                        new PointF(tail.X + normalX * 2.8f * scale, tail.Y + normalY * 2.8f * scale),
                        new PointF(tail.X - normalX * 2.8f * scale, tail.Y - normalY * 2.8f * scale) });
                }
            }
        }

        private Bitmap GetQuotaValueImage(string value, Size size, float scale, int slot)
        {
            string key = value + "|" + size.Width + "|" + scale.ToString("R", CultureInfo.InvariantCulture);
            if (quotaValueImages[slot] != null && quotaValueImageKeys[slot] == key)
                return quotaValueImages[slot];
            if (quotaValueImages[slot] != null) quotaValueImages[slot].Dispose();
            Bitmap image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using (Graphics graphics = Graphics.FromImage(image))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(34, 38, 54)))
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                format.Alignment = format.LineAlignment = StringAlignment.Center;
                format.FormatFlags = StringFormatFlags.NoWrap;
                float fontSize = Math.Max(6f, 19f * scale);
                Font font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
                try
                {
                    while (graphics.MeasureString(value, font, int.MaxValue, format).Width >
                        size.Width - 14f * scale && fontSize > 4f)
                    {
                        font.Dispose();
                        fontSize -= 0.5f;
                        font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
                    }
                    graphics.DrawString(value, font, brush,
                        new RectangleF(0, -0.5f * scale, size.Width, size.Height), format);
                }
                finally { font.Dispose(); }
            }
            quotaValueImageKeys[slot] = key;
            quotaValueImages[slot] = image;
            return image;
        }

        private static void DrawQuotaChangeArrow(Graphics graphics, Rectangle circle,
            float scale, int direction, float opacity)
        {
            Color color = direction < 0 ? Color.FromArgb(22, 163, 105) : Color.FromArgb(225, 69, 80);
            float x = circle.Left + circle.Width / 2f;
            float y = circle.Top + circle.Height / 2f;
            float tip = y - direction * 7f * scale;
            using (Pen pen = new Pen(Color.FromArgb((int)(255f * opacity), color),
                Math.Max(1.2f, 2.5f * scale)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                graphics.DrawLine(pen, x, y + direction * 7f * scale, x, tip);
                graphics.DrawLines(pen, new PointF[] {
                    new PointF(x - 5.5f * scale, tip + direction * 5.5f * scale),
                    new PointF(x, tip),
                    new PointF(x + 5.5f * scale, tip + direction * 5.5f * scale) });
            }
        }

        private static GraphicsPath RoundedRectangle(
            Rectangle bounds, int radius)
        {
            int diameter = Math.Max(2, radius * 2);
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top,
                diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top,
                diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter,
                diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter,
                diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        private PetMood GetPersistentMood()
        {
            return GetHighestUsedPercent() >= NervousUsedPercentThreshold
                ? PetMood.Nervous
                : PetMood.Normal;
        }

        private int GetHighestUsedPercent()
        {
            int highest = 0;
            if (primaryUsedPercent.HasValue)
            {
                highest = Math.Max(highest, primaryUsedPercent.Value);
            }
            if (secondaryUsedPercent.HasValue)
            {
                highest = Math.Max(highest, secondaryUsedPercent.Value);
            }
            return highest;
        }

        private string GetMoodHint()
        {
            if (GetHighestUsedPercent() >= 100)
            {
                return "（额度已到上限）";
            }
            if (mood == PetMood.Happy)
            {
                return "（额度重置啦！）";
            }
            if (mood == PetMood.Nervous)
            {
                return "（额度快到上限啦…）";
            }
            return string.Empty;
        }

        private Color GetMoodHintColor()
        {
            if (mood == PetMood.Happy)
            {
                return Color.FromArgb(244, 114, 182);
            }
            if (mood == PetMood.Nervous)
            {
                return Color.FromArgb(251, 191, 36);
            }
            return Color.FromArgb(151, 178, 207);
        }

        private static bool HasQuotaWindowReset(
            int? previousUsedPercent,
            DateTime? previousResetAtUtc,
            int? currentUsedPercent,
            DateTime? currentResetAtUtc)
        {
            if (!previousUsedPercent.HasValue ||
                !currentUsedPercent.HasValue)
            {
                return false;
            }

            bool nextWindow = previousResetAtUtc.HasValue &&
                currentResetAtUtc.HasValue &&
                currentResetAtUtc.Value >
                    previousResetAtUtc.Value.AddMinutes(1);
            if (nextWindow)
            {
                return true;
            }
            if (currentUsedPercent.Value >= previousUsedPercent.Value)
            {
                return false;
            }

            int drop = previousUsedPercent.Value -
                currentUsedPercent.Value;
            bool clearFallbackReset =
                drop >= ResetFallbackMinimumDropPercent &&
                currentUsedPercent.Value <= 20;
            return clearFallbackReset;
        }

        private static DateTime? ReadResetAt(UsageWindowSnapshot window)
        {
            return window == null ? null : window.ResetsAtUtc;
        }

        private static int? ReadUsedPercent(UsageWindowSnapshot window)
        {
            if (window == null)
            {
                return null;
            }
            return Math.Max(0, Math.Min(100, window.UsedPercent));
        }

        private int? GetDisplayedPercent(int? usedPercent)
        {
            if (!usedPercent.HasValue)
            {
                return null;
            }
            return usageDisplayMode == PetUsageDisplayMode.Remaining
                ? 100 - usedPercent.Value
                : usedPercent.Value;
        }

        private static string FormatPercent(int? value)
        {
            return value.HasValue ? value.Value + "%" : "--";
        }

        private static string FormatResetDate(DateTime? value)
        {
            return value.HasValue
                ? value.Value.ToLocalTime().ToString("MM/dd HH:mm",
                    CultureInfo.InvariantCulture)
                : "--/-- --:--";
        }

        private static int ScaleDesign(int value, float scale)
        {
            return (int)Math.Round(value * scale,
                MidpointRounding.AwayFromZero);
        }

        private void ApplyScaledClientSize()
        {
            float scale = DpiScaleFactor * petScalePercent / 100f;
            ClientSize = new Size(
                Math.Max(1, ScaleDesign(WindowDesignWidth, scale)),
                Math.Max(1, ScaleDesign(DesignHeight, scale)));
        }

        private bool IsTransparentPoint(IntPtr packedScreenPoint)
        {
            if (renderedImage == null)
            {
                return false;
            }

            long packed = packedScreenPoint.ToInt64();
            int screenX = (short)(packed & 0xffff);
            int screenY = (short)((packed >> 16) & 0xffff);
            int x = screenX - Left;
            int y = screenY - Top;
            if (x < 0 || y < 0 ||
                x >= renderedImage.Width || y >= renderedImage.Height)
            {
                return true;
            }

            return renderedImage.GetPixel(x, y).A < 12;
        }

        private Point ClampToWorkArea(Point value, Rectangle area)
        {
            return new Point(
                Math.Max(area.Left + 8,
                    Math.Min(value.X, area.Right - Width - 8)),
                Math.Max(area.Top + 8,
                    Math.Min(value.Y, area.Bottom - Height - 8)));
        }

#if USAGEPEEK_QA
        private bool EnsureVisibleInWorkArea(Rectangle area)
        {
            Point corrected = ClampToWorkArea(Location, area);
            if (corrected == Location)
            {
                return false;
            }

            Location = corrected;
            ApplyLayeredImage();
            RaiseLocationCommitted();
            return true;
        }
#endif

        private void RecoverDisplayLocation(object sender, EventArgs e)
        {
            displayRecoveryTimer.Stop();
            if (!EnsureVisibleOnAvailableScreen() && Visible)
            {
                // A DPI change may already have moved the window before this
                // delayed pass. Persist the final position either way.
                RaiseLocationCommitted();
            }
        }

        private void RaiseLocationCommitted()
        {
            EventHandler committed = LocationCommitted;
            if (committed != null)
            {
                committed(this, EventArgs.Empty);
            }
        }

        private void TrackBubbleHover(object sender, MouseEventArgs e)
        {
            if (dragging || e.Button != MouseButtons.None ||
                (ContextMenuStrip != null && ContextMenuStrip.Visible))
            {
                if (bubbleHovered)
                {
                    bubbleHovered = false;
                    UpdateStaleTooltip();
                }
                return;
            }

            bool nextHover = IsQuotaBubblePoint(e.Location);
            if (nextHover)
            {
                lastBubbleHoverScreenCursor = Cursor.Position;
            }
            if (nextHover != bubbleHovered || (nextHover && !staleTooltipVisible))
            {
                bubbleHovered = nextHover;
                UpdateStaleTooltip();
            }
        }

        private bool IsQuotaBubblePoint(Point point)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return false;
            float scale = ClientSize.Height / (float)DesignHeight;
            Rectangle capsule = GetQuotaCapsuleBounds(ClientSize.Width, scale);
            if (!capsule.Contains(point)) return false;
            float radius = capsule.Height / 2f;
            if (radius <= 0f || capsule.Width <= capsule.Height) return true;
            float centerY = capsule.Top + radius;
            float leftCenterX = capsule.Left + radius;
            float rightCenterX = capsule.Right - radius;
            float dx = 0f;
            if (point.X < leftCenterX) dx = leftCenterX - point.X;
            else if (point.X > rightCenterX) dx = point.X - rightCenterX;
            float dy = point.Y - centerY;
            return dx * dx + dy * dy <= radius * radius;
        }

        private bool TryGetVisibleStaleInfo(out DateTime? fetchedAtUtc)
        {
            fetchedAtUtc = null;
            if (combinedTpsMode && visibleTpsText != null)
            {
                return false;
            }
            if (visibleAntigravityQuota != null)
            {
                if (!visibleAntigravityQuota.IsStale) return false;
                fetchedAtUtc = visibleAntigravityQuota.FetchedAtUtc;
                return true;
            }
            if (!codexIsStale) return false;
            fetchedAtUtc = codexFetchedAtUtc;
            return true;
        }

        private static string FormatStaleSyncTime(DateTime? fetchedAtUtc)
        {
            if (!fetchedAtUtc.HasValue) return "--:--";
            DateTime value = fetchedAtUtc.Value;
            if (value == DateTime.MinValue || value == DateTime.MaxValue) return "--:--";
            DateTime utc = value.Kind == DateTimeKind.Local
                ? value.ToUniversalTime()
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            if (utc.Year <= 1970) return "--:--";
            return utc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        private void HideStaleTooltip()
        {
            staleTooltipVisible = false;
#if USAGEPEEK_QA
            staleTooltipText = null;
            staleTooltipPrefixText = null;
            staleTooltipBounds = Rectangle.Empty;
#endif
            if (staleTooltip != null) staleTooltip.Hide();
        }

        private void UpdateStaleTooltip()
        {
            if (IsDisposed || Disposing || !bubbleHovered || dragging ||
                (ContextMenuStrip != null && ContextMenuStrip.Visible))
            {
                HideStaleTooltip();
                return;
            }

            DateTime? fetchedAtUtc;
            if (!TryGetVisibleStaleInfo(out fetchedAtUtc))
            {
                HideStaleTooltip();
                return;
            }

            string prefixText = "上次同步 " + FormatStaleSyncTime(fetchedAtUtc) + " · ";
            float dpiScale = Math.Max(1f, DpiScaleFactor);
            StaleTooltipLayout layout = GetCachedStaleTooltipLayout(prefixText, StaleTooltipStatusText, dpiScale);

            float petScale = ClientSize.Height / (float)DesignHeight;
            Rectangle capsule = GetQuotaCapsuleBounds(ClientSize.Width, petScale);
            Rectangle capsuleScreen = new Rectangle(
                Left + capsule.Left, Top + capsule.Top, capsule.Width, capsule.Height);
            int gap = Math.Max(4, (int)Math.Round(6f * dpiScale, MidpointRounding.AwayFromZero));
            int margin = Math.Max(4, (int)Math.Round(4f * dpiScale, MidpointRounding.AwayFromZero));
            Rectangle workArea = Screen.FromRectangle(Bounds).WorkingArea;

            int minX = workArea.Left + margin;
            int maxX = workArea.Right - layout.PillWidth - margin;
            int minY = workArea.Top + margin;
            int maxY = workArea.Bottom - layout.PillHeight - margin;

            int pillX = capsuleScreen.Left + (capsuleScreen.Width - layout.PillWidth) / 2;
            if (maxX >= minX)
            {
                pillX = Math.Max(minX, Math.Min(pillX, maxX));
            }
            else
            {
                pillX = Math.Max(workArea.Left, Math.Min(pillX, workArea.Right - layout.PillWidth));
            }

            int aboveY = capsuleScreen.Top - gap - layout.PillHeight;
            int belowY = capsuleScreen.Bottom + gap;
            int pillY;
            if (aboveY >= minY && aboveY <= maxY)
            {
                pillY = aboveY;
            }
            else if (belowY >= minY && belowY <= maxY)
            {
                pillY = belowY;
            }
            else if (belowY >= workArea.Top && belowY + layout.PillHeight <= workArea.Bottom)
            {
                pillY = belowY;
            }
            else if (aboveY >= workArea.Top && aboveY + layout.PillHeight <= workArea.Bottom)
            {
                pillY = aboveY;
            }
            else
            {
                int spaceAbove = capsuleScreen.Top - workArea.Top;
                int spaceBelow = workArea.Bottom - capsuleScreen.Bottom;
                pillY = spaceBelow >= spaceAbove ? belowY : aboveY;
                if (maxY >= minY)
                {
                    pillY = Math.Max(minY, Math.Min(pillY, maxY));
                }
                else
                {
                    pillY = Math.Max(workArea.Top, Math.Min(pillY, workArea.Bottom - layout.PillHeight));
                }
            }

            staleTooltipVisible = true;
#if USAGEPEEK_QA
            staleTooltipPrefixText = prefixText;
            staleTooltipText = prefixText + StaleTooltipStatusText;
            staleTooltipBounds = new Rectangle(pillX, pillY, layout.PillWidth, layout.PillHeight);
#endif

            if (!Visible || !IsHandleCreated)
            {
                if (staleTooltip != null) staleTooltip.Hide();
                return;
            }

            if (staleTooltip == null) staleTooltip = new PetStaleTooltipWindow();
            Point windowLocation = new Point(pillX - layout.ShadowLeft, pillY - layout.ShadowTop);
            staleTooltip.ShowOrUpdate(Handle, TopMost, windowLocation,
                prefixText, StaleTooltipStatusText, dpiScale, layout);
        }

        private StaleTooltipLayout GetCachedStaleTooltipLayout(
            string prefixText, string statusText, float dpiScale)
        {
            string key = prefixText + "|" + statusText + "|" +
                dpiScale.ToString("R", CultureInfo.InvariantCulture);
            if (cachedStaleTooltipLayoutKey == key)
            {
                return cachedStaleTooltipLayout;
            }
            cachedStaleTooltipLayout = MeasureStaleTooltipLayout(prefixText, statusText, dpiScale);
            cachedStaleTooltipLayoutKey = key;
            return cachedStaleTooltipLayout;
        }

        private static StaleTooltipLayout MeasureStaleTooltipLayout(
            string prefixText, string statusText, float dpiScale)
        {
            float fontSize = Math.Max(8f, 11.2f * dpiScale);
            float prefixWidth;
            float statusWidth;
            float textHeight;
            using (Bitmap probe = new Bitmap(1, 1, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(probe))
            using (Font font = new Font("Microsoft YaHei UI", fontSize, FontStyle.Regular, GraphicsUnit.Pixel))
            using (StringFormat format = CreateStaleTooltipStringFormat())
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                prefixWidth = graphics.MeasureString(prefixText, font, int.MaxValue, format).Width;
                statusWidth = graphics.MeasureString(statusText, font, int.MaxValue, format).Width;
                textHeight = font.GetHeight(graphics);
            }

            int padX = Math.Max(8, (int)Math.Round(10f * dpiScale, MidpointRounding.AwayFromZero));
            int padY = Math.Max(4, (int)Math.Round(5f * dpiScale, MidpointRounding.AwayFromZero));
            int pillWidth = Math.Max(1, (int)Math.Ceiling(prefixWidth + statusWidth) + padX * 2);
            int pillHeight = Math.Max(
                (int)Math.Round(24f * dpiScale, MidpointRounding.AwayFromZero),
                (int)Math.Ceiling(textHeight) + padY * 2);
            int shadowLeft = Math.Max(3, (int)Math.Round(4f * dpiScale, MidpointRounding.AwayFromZero));
            int shadowTop = Math.Max(2, (int)Math.Round(2f * dpiScale, MidpointRounding.AwayFromZero));
            int shadowBottom = Math.Max(4, (int)Math.Round(6f * dpiScale, MidpointRounding.AwayFromZero));
            return new StaleTooltipLayout(
                pillWidth, pillHeight, shadowLeft, shadowTop, shadowLeft, shadowBottom,
                fontSize, prefixWidth);
        }

        private static StringFormat CreateStaleTooltipStringFormat()
        {
            StringFormat format = new StringFormat(StringFormat.GenericTypographic);
            format.Alignment = StringAlignment.Near;
            format.LineAlignment = StringAlignment.Center;
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return format;
        }

        private static void RenderStaleTooltipSurface(
            Graphics graphics,
            StaleTooltipLayout layout,
            string prefixText,
            string statusText,
            float dpiScale)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.Clear(Color.Transparent);
                graphics.CompositingMode = CompositingMode.SourceOver;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                RectangleF pillRect = new RectangleF(
                    layout.ShadowLeft + 0.5f,
                    layout.ShadowTop + 0.5f,
                    Math.Max(1f, layout.PillWidth - 1f),
                    Math.Max(1f, layout.PillHeight - 1f));
                float radius = Math.Min(9f * dpiScale, pillRect.Height * 0.45f);

                RectangleF outerShadow = new RectangleF(
                    pillRect.X - 0.5f * dpiScale,
                    pillRect.Y + 1.8f * dpiScale,
                    pillRect.Width + 1.0f * dpiScale,
                    pillRect.Height + 1.2f * dpiScale);
                using (GraphicsPath shadowPath = RoundedRectangleF(outerShadow, radius + 0.6f * dpiScale))
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(30, 0, 0, 0)))
                    graphics.FillPath(shadowBrush, shadowPath);

                RectangleF innerShadow = new RectangleF(
                    pillRect.X,
                    pillRect.Y + 1.2f * dpiScale,
                    pillRect.Width,
                    pillRect.Height);
                using (GraphicsPath shadowPath = RoundedRectangleF(innerShadow, radius))
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(64, 0, 0, 0)))
                    graphics.FillPath(shadowBrush, shadowPath);

                using (GraphicsPath pillPath = RoundedRectangleF(pillRect, radius))
                using (SolidBrush fill = new SolidBrush(StaleTooltipFillColor))
                using (Pen border = new Pen(StaleTooltipBorderColor, Math.Max(1f, dpiScale)))
                {
                    graphics.FillPath(fill, pillPath);
                    graphics.DrawPath(border, pillPath);
                }

                using (Bitmap textImage = new Bitmap(
                    Math.Max(1, layout.PillWidth), Math.Max(1, layout.PillHeight),
                    PixelFormat.Format32bppPArgb))
                {
                    textImage.SetResolution(graphics.DpiX, graphics.DpiY);
                    using (Graphics textGraphics = Graphics.FromImage(textImage))
                    using (Font font = new Font("Microsoft YaHei UI", layout.FontSize, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (SolidBrush prefixBrush = new SolidBrush(StaleTooltipTextColor))
                    using (SolidBrush statusBrush = new SolidBrush(StaleTooltipAmberColor))
                    using (StringFormat format = CreateStaleTooltipStringFormat())
                    {
                        textGraphics.CompositingMode = CompositingMode.SourceCopy;
                        textGraphics.Clear(Color.Transparent);
                        textGraphics.CompositingMode = CompositingMode.SourceOver;
                        textGraphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        textGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        textGraphics.DrawString(prefixText, font, prefixBrush,
                            new RectangleF(0f, 0f, layout.PillWidth, layout.PillHeight), format);
                        textGraphics.DrawString(statusText, font, statusBrush,
                            new RectangleF(layout.PrefixWidth, 0f,
                                Math.Max(1f, layout.PillWidth - layout.PrefixWidth), layout.PillHeight), format);
                    }

                    Rectangle ink = FindVisibleTextBounds(textImage);
                    if (!ink.IsEmpty)
                    {
                        int drawX = layout.ShadowLeft +
                            (int)Math.Round((layout.PillWidth - ink.Width) / 2f - ink.Left);
                        int drawY = layout.ShadowTop +
                            (int)Math.Round((layout.PillHeight - ink.Height) / 2f - ink.Top);
                        graphics.DrawImageUnscaled(textImage, drawX, drawY);
                    }
                }
            }
            finally { graphics.Restore(state); }
        }

#if USAGEPEEK_QA
        private static Bitmap RenderStaleTooltipBitmap(
            string prefixText, string statusText, float dpiScale)
        {
            StaleTooltipLayout layout = MeasureStaleTooltipLayout(prefixText, statusText, dpiScale);
            Bitmap bitmap = new Bitmap(layout.SurfaceWidth, layout.SurfaceHeight, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
                RenderStaleTooltipSurface(graphics, layout, prefixText, statusText, dpiScale);
            return bitmap;
        }
#endif

        private static GraphicsPath RoundedRectangleF(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (bounds.Width <= 0f || bounds.Height <= 0f) return path;
            float safeRadius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) * 0.5f);
            if (safeRadius < 0.25f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float diameter = safeRadius * 2f;
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180f, 90f);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270f, 90f);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private void TrackHoverPetting(object sender, MouseEventArgs e)
        {
            if (dragging || e.Button != MouseButtons.None ||
                !IsPetSurfacePoint(e.Location))
            {
                ResetPettingGesture();
                return;
            }

            int tick = Environment.TickCount;
            if (RegisterPettingMotion(e.X, tick))
            {
                StartPettingAnimation(e.X);
            }
        }

        private bool RegisterPettingMotion(int x, int tick)
        {
            float scale = Height / (float)DesignHeight;
            int minimumStroke = Math.Max(4,
                ScaleDesign(PettingMinimumStrokeDesignPixels, scale));
            int minimumTravel = Math.Max(minimumStroke * 2,
                ScaleDesign(PettingMinimumTravelDesignPixels, scale));

            if (!pettingGestureTracking ||
                ElapsedTicks(tick, pettingGestureLastTick) >
                    PettingGestureTimeoutMilliseconds)
            {
                ResetPettingGesture();
                pettingGestureTracking = true;
                pettingGestureLastX = x;
                pettingGestureLastTick = tick;
                return false;
            }

            int delta = x - pettingGestureLastX;
            pettingGestureLastX = x;
            pettingGestureLastTick = tick;
            int distance = Math.Abs(delta);
            if (distance < 2)
            {
                return false;
            }

            int direction = Math.Sign(delta);
            pettingGestureTotalDistance += distance;
            if (pettingGestureDirection == 0)
            {
                pettingGestureDirection = direction;
                pettingGestureSegmentDistance = distance;
                return false;
            }

            if (direction == pettingGestureDirection)
            {
                pettingGestureSegmentDistance += distance;
            }
            else
            {
                if (pettingGestureSegmentDistance >= minimumStroke)
                {
                    pettingGestureHasReversed = true;
                }
                pettingGestureDirection = direction;
                pettingGestureSegmentDistance = distance;
            }

            if (!pettingGestureHasReversed ||
                pettingGestureSegmentDistance < minimumStroke ||
                pettingGestureTotalDistance < minimumTravel)
            {
                return false;
            }

            bool coolingDown = hasPettingTriggerTick &&
                ElapsedTicks(tick, lastPettingTriggerTick) <
                    PettingTriggerCooldownMilliseconds;
            ResetPettingGesture();
            if (coolingDown)
            {
                return false;
            }

            hasPettingTriggerTick = true;
            lastPettingTriggerTick = tick;
            return true;
        }

        private bool IsPetSurfacePoint(Point point)
        {
            if (renderedImage == null || point.X < 0 || point.Y < 0 ||
                point.X >= renderedImage.Width ||
                point.Y >= renderedImage.Height)
            {
                return false;
            }

            float scale = Height / (float)DesignHeight;
            if (point.Y < ScaleDesign(PetSurfaceMinimumYDesign, scale))
            {
                return false;
            }
            if (point.Y >= Height -
                ScaleDesign(PetHintDesignHeight, scale))
            {
                return false;
            }
            return renderedImage.GetPixel(point.X, point.Y).A >= 24;
        }

        private void ResetPettingGesture()
        {
            pettingGestureTracking = false;
            pettingGestureHasReversed = false;
            pettingGestureDirection = 0;
            pettingGestureSegmentDistance = 0;
            pettingGestureTotalDistance = 0;
        }

        private static uint ElapsedTicks(int current, int previous)
        {
            return unchecked((uint)(current - previous));
        }

        private void StartHappyMood()
        {
            PauseRoamingForOverlay();
            mood = PetMood.Happy;
            moodAnimationProgress = 0f;
            happyBlend = 0.15f;
            moodStopwatch.Restart();
        }

        private void AdvanceMoodAnimation()
        {
            if (!moodStopwatch.IsRunning) return;
            double elapsed = moodStopwatch.Elapsed.TotalMilliseconds;
            if (elapsed >= HappyMoodDurationMilliseconds)
            {
                CompleteHappyMood(false);
                return;
            }

            moodAnimationProgress = (float)(elapsed /
                HappyMoodDurationMilliseconds);
        }

        private void CompleteHappyMood(bool redraw = true)
        {
            moodStopwatch.Reset();
            moodAnimationProgress = 0f;
            happyBlend = 0f;
            mood = GetPersistentMood();
            if (redraw) ApplyLayeredImage();
        }

        private void StartPettingAnimation(int contactX)
        {
            PauseRoamingForOverlay();
            float ratio = Width > 0 ? contactX / (float)Width : 0.62f;
            pettingContactXRatio = Math.Max(0.32f,
                Math.Min(0.72f, ratio));
            pettingProgress = 0f;
            pettingActive = true;
            pettingStopwatch.Restart();
            ApplyLayeredImage();
        }

        private void AdvancePettingAnimation()
        {
            if (!pettingStopwatch.IsRunning) return;
            double elapsed = pettingStopwatch.Elapsed.TotalMilliseconds;
            if (elapsed >= PettingAnimationDurationMilliseconds)
            {
                StopPettingAnimation(false);
                return;
            }

            pettingProgress = (float)(elapsed /
                PettingAnimationDurationMilliseconds);
        }

        private void StopPettingAnimation(bool redraw)
        {
            bool changed = pettingActive;
            pettingStopwatch.Reset();
            pettingActive = false;
            pettingProgress = 0f;
            if (redraw && changed)
            {
                ApplyLayeredImage();
            }
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            dragging = true;
            moved = false;
            quotaCirclePressed = !(combinedTpsMode && visibleTpsText != null) && IsQuotaCirclePoint(e.Location);
            antigravityCirclePressed = visibleAntigravityQuota != null;
            dragStartWindow = Location;
            dragStartCursor = PointToScreen(e.Location);
            Capture = true;
            Cursor = Cursors.SizeAll;
            StopPettingAnimation(false);
            ResetPettingGesture();
            ResetDesktopMotion();
            ResetMotionDynamics(false);
        }

        private void ContinueDrag(object sender, MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left)
            {
                return;
            }

            Point cursor = Cursor.Position;
            int deltaX = cursor.X - dragStartCursor.X;
            int deltaY = cursor.Y - dragStartCursor.Y;
            if (!moved && Math.Abs(deltaX) + Math.Abs(deltaY) < 5)
            {
                return;
            }

            moved = true;
            if (bubbleHovered)
            {
                bubbleHovered = false;
                HideStaleTooltip();
            }
            Point requested = new Point(
                dragStartWindow.X + deltaX,
                dragStartWindow.Y + deltaY);
            Screen target = Screen.FromPoint(cursor);
            Location = ClampToWorkArea(requested, target.WorkingArea);
        }

        private void EndDrag(object sender, MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left)
            {
                return;
            }

            dragging = false;
            bool refreshCircle = quotaCirclePressed;
            bool refreshAntigravity = antigravityCirclePressed;
            quotaCirclePressed = false;
            Capture = false;
            Cursor = quotaRefreshInProgress ? Cursors.AppStarting : Cursors.Hand;
            if (moved)
            {
                ApplyLayeredImage();
                RaiseLocationCommitted();
                return;
            }

            if (refreshCircle)
            {
                if (!(refreshAntigravity ? antigravityRefreshInProgress : quotaRefreshInProgress) && IsQuotaCirclePoint(e.Location))
                {
                    EventHandler refresh = refreshAntigravity ? AntigravityRefreshRequested : RefreshRequested;
                    if (refresh != null) refresh(this, EventArgs.Empty);
                }
                return;
            }
            if (bubbleHovered)
            {
                bubbleHovered = false;
                HideStaleTooltip();
            }

            EventHandler requested = DetailsRequested;
            if (requested != null)
            {
                requested(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!dragging || Capture) return;
            dragging = false;
            quotaCirclePressed = false;
            Cursor = quotaRefreshInProgress ? Cursors.AppStarting : Cursors.Hand;
            if (Disposing || IsDisposed) return;
            ApplyLayeredImage();
            if (moved) RaiseLocationCommitted();
            else UpdateStaleTooltip();
        }

        private bool IsQuotaCirclePoint(Point point)
        {
            float scale = ClientSize.Height / (float)DesignHeight;
            Rectangle circle = GetQuotaCircleBounds(ClientSize.Width, scale);
            float radiusX = circle.Width / 2f;
            float radiusY = circle.Height / 2f;
            float x = (point.X - circle.Left - radiusX) / radiusX;
            float y = (point.Y - circle.Top - radiusY) / radiusY;
            return x * x + y * y <= 1f;
        }

        private struct StaleTooltipLayout
        {
            public StaleTooltipLayout(
                int pillWidth, int pillHeight,
                int shadowLeft, int shadowTop, int shadowRight, int shadowBottom,
                float fontSize, float prefixWidth)
            {
                PillWidth = pillWidth;
                PillHeight = pillHeight;
                ShadowLeft = shadowLeft;
                ShadowTop = shadowTop;
                ShadowRight = shadowRight;
                ShadowBottom = shadowBottom;
                FontSize = fontSize;
                PrefixWidth = prefixWidth;
            }

            public int PillWidth;
            public int PillHeight;
            public int ShadowLeft;
            public int ShadowTop;
            public int ShadowRight;
            public int ShadowBottom;
            public float FontSize;
            public float PrefixWidth;

            public int SurfaceWidth { get { return PillWidth + ShadowLeft + ShadowRight; } }
            public int SurfaceHeight { get { return PillHeight + ShadowTop + ShadowBottom; } }
        }

        private sealed class PetStaleTooltipWindow : NativeWindow, IDisposable
        {
            private const uint SwpNoSize = 0x0001u;
            private const uint SwpNoMove = 0x0002u;
            private const uint SwpNoActivate = 0x0010u;
            private static readonly IntPtr HwndTopMost = new IntPtr(-1);
            private static readonly IntPtr HwndNoTopMost = new IntPtr(-2);

            private LayeredPetSurface surface;
            private string cachedRenderKey;
            private IntPtr ownerHandle;
            private bool topMost;
            private bool visible;
            private bool disposed;

            internal bool LayeredImageApplied { get; private set; }

            internal void ShowOrUpdate(
                IntPtr ownerWindow,
                bool ownerTopMost,
                Point windowLocation,
                string prefixText,
                string statusText,
                float dpiScale,
                StaleTooltipLayout layout)
            {
                if (disposed || ownerWindow == IntPtr.Zero) return;
                EnsureHandle(ownerWindow, ownerTopMost);
                if (Handle == IntPtr.Zero) return;

                int width = Math.Max(1, layout.SurfaceWidth);
                int height = Math.Max(1, layout.SurfaceHeight);
                string renderKey = prefixText + "|" + statusText + "|" +
                    dpiScale.ToString("R", CultureInfo.InvariantCulture) + "|" +
                    width + "x" + height;
                if (surface == null || surface.Image.Width != width ||
                    surface.Image.Height != height || cachedRenderKey != renderKey)
                {
                    if (surface == null || surface.Image.Width != width || surface.Image.Height != height)
                    {
                        if (surface != null) surface.Dispose();
                        surface = new LayeredPetSurface(width, height);
                    }
                    RenderStaleTooltipSurface(surface.Graphics, layout, prefixText, statusText, dpiScale);
                    surface.Graphics.Flush(FlushIntention.Sync);
                    cachedRenderKey = renderKey;
                }

                NativePoint destination = new NativePoint(windowLocation.X, windowLocation.Y);
                NativePoint source = new NativePoint(0, 0);
                NativeSize size = new NativeSize(width, height);
                BlendFunction blend = new BlendFunction();
                blend.BlendOp = AcSrcOver;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = AcSrcAlpha;
                LayeredImageApplied = UpdateLayeredWindow(
                    Handle, IntPtr.Zero, ref destination,
                    ref size, surface.MemoryDc, ref source, 0, ref blend, UlwAlpha);

                if (!visible)
                {
                    ShowWindow(Handle, SwShowNoActivate);
                    visible = true;
                }
                if (ownerTopMost)
                {
                    SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0,
                        SwpNoMove | SwpNoSize | SwpNoActivate);
                }
            }

            internal void Hide()
            {
                if (visible && Handle != IntPtr.Zero)
                {
                    ShowWindow(Handle, SwHide);
                }
                visible = false;
            }

            internal void SyncTopMost(bool ownerTopMost)
            {
                topMost = ownerTopMost;
                if (Handle != IntPtr.Zero)
                {
                    SetWindowPos(Handle, ownerTopMost ? HwndTopMost : HwndNoTopMost,
                        0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                }
            }

            internal void DestroyPopupHandle()
            {
                Hide();
                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }
                ownerHandle = IntPtr.Zero;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmMouseActivate)
                {
                    m.Result = new IntPtr(MaNoActivate);
                    return;
                }
                if (m.Msg == WmNcHitTest)
                {
                    m.Result = new IntPtr(HtTransparent);
                    return;
                }
                base.WndProc(ref m);
            }

            private void EnsureHandle(IntPtr ownerWindow, bool ownerTopMost)
            {
                if (Handle != IntPtr.Zero && ownerHandle == ownerWindow)
                {
                    if (topMost != ownerTopMost) SyncTopMost(ownerTopMost);
                    return;
                }

                DestroyPopupHandle();
                CreateParams parameters = new CreateParams();
                parameters.Caption = "UsagePeek.PetStaleTooltip";
                parameters.Style = WsPopup;
                parameters.ExStyle = WsExLayered | WsExToolWindow |
                    WsExNoActivate | WsExTransparent |
                    (ownerTopMost ? WsExTopMost : 0);
                parameters.Parent = ownerWindow;
                parameters.X = 0;
                parameters.Y = 0;
                parameters.Width = 1;
                parameters.Height = 1;
                CreateHandle(parameters);
                ownerHandle = ownerWindow;
                topMost = ownerTopMost;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                DestroyPopupHandle();
                if (surface != null)
                {
                    surface.Dispose();
                    surface = null;
                }
                GC.SuppressFinalize(this);
            }
        }

        private struct PettingPose
        {
            public PettingPose(float scaleX, float scaleY, int offsetY)
            {
                ScaleX = scaleX;
                ScaleY = scaleY;
                OffsetY = offsetY;
            }

            public static PettingPose Resting
            {
                get { return new PettingPose(1f, 1f, 0); }
            }

            public float ScaleX;
            public float ScaleY;
            public int OffsetY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public NativePoint(int x, int y)
            {
                X = x;
                Y = y;
            }

            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize
        {
            public NativeSize(int width, int height)
            {
                Width = width;
                Height = height;
            }

            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BlendFunction
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }
    }
}
