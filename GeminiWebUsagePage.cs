using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace UsagePeek
{
    internal static class GeminiWebUsagePage
    {
        private const int MaximumTextElements = 240;

        public static UsageSnapshot Read(CancellationToken cancellation)
        {
            var browserWindow = new AndCondition(
                new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1"),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            var document = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                new PropertyCondition(AutomationElement.AutomationIdProperty, "RootWebArea"));
            UsageSnapshot snapshot = null;
            try
            {
                UsageSnapshot client = ReadDesktopClient(document, cancellation);
                if (client != null) return client;
                foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, browserWindow))
                {
                    if (cancellation.IsCancellationRequested) return null;
                    string process = ReadProcessName(window.Current.ProcessId);
                    if (process != "chrome" && process != "msedge") continue;

                    UsageSnapshot captured = ReadWindow(window, document, cancellation);
                    if (captured == null) continue;
                    if (snapshot != null) return null;
                    snapshot = captured;
                }
            }
            catch (ElementNotAvailableException) { return null; }
            catch (COMException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidOperationException) { return null; }
            return snapshot;
        }

        private static UsageSnapshot ReadDesktopClient(Condition document, CancellationToken cancellation)
        {
            UsageSnapshot snapshot = null;
            foreach (Process process in Process.GetProcessesByName("Gemini"))
            {
                using (process)
                {
                    if (cancellation.IsCancellationRequested) return null;
                    try
                    {
                        IntPtr handle = process.MainWindowHandle;
                        if (handle == IntPtr.Zero || !IsWindowVisible(handle) || IsIconic(handle)) continue;
                        AutomationElement window = AutomationElement.FromHandle(handle);
                        UsageSnapshot captured = window == null ? null : ReadWindow(window, document, cancellation);
                        if (captured == null) captured = ReadClientRenderer(handle, document, cancellation);
                        if (captured == null) continue;
                        if (snapshot != null) return null;
                        snapshot = captured;
                    }
                    catch (ElementNotAvailableException) { }
                    catch (COMException) { }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            return snapshot;
        }

        private static UsageSnapshot ReadWindow(AutomationElement window, Condition document, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested) return null;
            AutomationElement page = window.FindFirst(TreeScope.Subtree, document);
            string address = UsageAddress(page);
            if (!GeminiWebQuota.IsUsagePage(address)) return null;
            UsageSnapshot captured = ReadSnapshot(page, cancellation);
            return string.Equals(address, UsageAddress(page), StringComparison.Ordinal) ? captured : null;
        }

        private static UsageSnapshot ReadClientRenderer(IntPtr windowHandle, Condition document, CancellationToken cancellation)
        {
            if (windowHandle == IntPtr.Zero || cancellation.IsCancellationRequested) return null;
            // The embedded Chromium document can be exposed by the renderer's HWND separately from the host.
            var renderers = new List<IntPtr>();
            var className = new StringBuilder(80);
            EnumChildWindows(windowHandle, delegate(IntPtr child, IntPtr unused)
            {
                if (cancellation.IsCancellationRequested) return false;
                if (!IsWindowVisible(child) || GetClassName(child, className, className.Capacity) == 0 ||
                    className.ToString() != "Chrome_RenderWidgetHostHWND") return true;
                int processId;
                GetWindowThreadProcessId(child, out processId);
                string process = ReadProcessName(processId);
                if (process == "gemini" || process == "msedgewebview2") renderers.Add(child);
                return true;
            }, IntPtr.Zero);
            foreach (IntPtr child in renderers)
            {
                if (cancellation.IsCancellationRequested) return null;
                AutomationElement renderer = AutomationElement.FromHandle(child);
                if (renderer == null) continue;
                UsageSnapshot captured = ReadWindow(renderer, document, cancellation);
                if (captured != null) return captured;
            }
            return null;
        }

        private static UsageSnapshot ReadSnapshot(AutomationElement page, CancellationToken cancellation)
        {
            DateTime now = DateTime.UtcNow;
            UsageSnapshot fromDocument = null;
            object pattern;
            if (page.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
            {
                string text = ((TextPattern)pattern).DocumentRange.GetText(GeminiWebQuota.MaximumPageTextLength + 1);
                fromDocument = GeminiWebQuota.ParsePage(text, now, TimeZoneInfo.Local);
                if (fromDocument != null && fromDocument.PlanObservedAtUtc.HasValue &&
                    fromDocument.Primary != null && fromDocument.Primary.ResetsAtUtc.HasValue &&
                    fromDocument.Secondary != null && fromDocument.Secondary.ResetsAtUtc.HasValue) return fromDocument;
            }

            var labels = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
            var lines = new StringBuilder();
            AutomationElementCollection elements = page.FindAll(TreeScope.Descendants, labels);
            for (int i = 0; i < Math.Min(elements.Count, MaximumTextElements); i++)
            {
                if (cancellation.IsCancellationRequested) return null;
                lines.AppendLine(elements[i].Current.Name);
                if (lines.Length > GeminiWebQuota.MaximumPageTextLength) break;
            }
            UsageSnapshot fromLabels = GeminiWebQuota.ParsePage(lines.ToString(), now, TimeZoneInfo.Local);
            if (fromDocument == null || fromLabels == null) return fromDocument ?? fromLabels;
            if (fromDocument.PlanObservedAtUtc.HasValue && fromLabels.PlanObservedAtUtc.HasValue &&
                fromDocument.PlanType != fromLabels.PlanType) return null;
            return EvidenceCount(fromLabels) > EvidenceCount(fromDocument) ? fromLabels : fromDocument;
        }

        private static int EvidenceCount(UsageSnapshot snapshot)
        {
            int evidence = snapshot.PlanObservedAtUtc.HasValue ? 5 : 0;
            if (snapshot.Primary != null) evidence += snapshot.Primary.ResetsAtUtc.HasValue ? 2 : 1;
            if (snapshot.Secondary != null) evidence += snapshot.Secondary.ResetsAtUtc.HasValue ? 2 : 1;
            return evidence;
        }

        private static string UsageAddress(AutomationElement page)
        {
            return page == null ? null : page.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;
        }

        private static string ReadProcessName(int processId)
        {
            try
            {
                using (Process process = Process.GetProcessById(processId))
                    return process.ProcessName.ToLowerInvariant();
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (Win32Exception) { return null; }
        }

        private delegate bool EnumChildWindowCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumChildWindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int maximumLength);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    }
}
