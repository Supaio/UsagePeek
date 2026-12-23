using System;
using System.IO;
using UsagePeek;

internal static class UpdateRollbackQa
{
    private static int failures;

    private static int Main()
    {
        VerifyApplyAndRollback();
        VerifyApplyAndCommit();
        VerifyBadHashKeepsCurrentVersion();
        VerifyPreviewUpgrade();
        VerifyBoundedDownload();

        if (failures > 0)
        {
            Console.Error.WriteLine("Update rollback QA failed: " + failures);
            return 1;
        }
        Console.WriteLine("Update rollback QA passed.");
        return 0;
    }

    private static void VerifyPreviewUpgrade()
    {
        Version preview = new Version(3, 0, 0, 0);
        Check(UpdateService.IsNewerRelease(new Version(3, 0, 0), preview, "3.0.0-preview"),
            "the local preview can upgrade to the matching stable release");
        Check(!UpdateService.IsNewerRelease(new Version(2, 0, 8), preview, "3.0.0-preview"),
            "the existing stable version is older than the preview");
        Check(!UpdateService.IsNewerRelease(new Version(3, 0, 0), preview, null),
            "an installed stable version does not offer the same release again");
    }

    private static void VerifyBoundedDownload()
    {
        const int limit = 100000;
        var sourceBytes = new byte[limit];
        sourceBytes[limit - 1] = 42;
        using (var source = new MemoryStream(sourceBytes))
        using (var staged = new MemoryStream())
        {
            UpdateService.CopyUpdateAsync(source, staged, limit).GetAwaiter().GetResult();
            Check(SameBytes(sourceBytes, staged.ToArray()),
                "update streaming preserves the complete package at the exact size limit");
        }

        using (var source = new MemoryStream(new byte[limit + 1]))
        using (var staged = new MemoryStream())
        {
            bool rejected = false;
            try { UpdateService.CopyUpdateAsync(source, staged, limit).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && staged.Length <= limit,
                "oversized update is rejected without writing beyond the size limit");
        }
    }

    private static void VerifyApplyAndRollback()
    {
        RunInTemporaryDirectory(delegate(string root)
        {
            string target = Path.Combine(root, "UsagePeek.exe");
            string staged = Path.Combine(root, "updates", "UsagePeek-1.2.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(staged));
            byte[] oldBytes = ExecutableBytes("old-version");
            byte[] newBytes = ExecutableBytes("new-version");
            File.WriteAllBytes(target, oldBytes);
            File.WriteAllBytes(staged, newBytes);

            UpdateReplacementTransaction transaction =
                new UpdateReplacementTransaction(staged, target,
                    ExecutableIntegrity.ComputeSha256(newBytes),
                    Path.GetDirectoryName(staged));
            transaction.Apply();
            Check(SameBytes(File.ReadAllBytes(target), newBytes),
                "apply installs the verified new executable");
            Check(File.Exists(transaction.BackupPath),
                "apply preserves a rollback backup");

            Check(transaction.Rollback(),
                "rollback reports a successful recovery");
            Check(SameBytes(File.ReadAllBytes(target), oldBytes),
                "rollback restores the original executable");
            Check(!File.Exists(transaction.BackupPath) &&
                    !File.Exists(staged),
                "rollback cleans the completed transaction files");
        });
    }

    private static void VerifyApplyAndCommit()
    {
        RunInTemporaryDirectory(delegate(string root)
        {
            string target = Path.Combine(root, "UsagePeek.exe");
            string staged = Path.Combine(root, "updates", "UsagePeek-1.2.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(staged));
            byte[] newBytes = ExecutableBytes("committed-version");
            File.WriteAllBytes(target, ExecutableBytes("old-version"));
            File.WriteAllBytes(staged, newBytes);

            UpdateReplacementTransaction transaction =
                new UpdateReplacementTransaction(staged, target,
                    ExecutableIntegrity.ComputeSha256(newBytes),
                    Path.GetDirectoryName(staged));
            transaction.Apply();
            transaction.Commit();

            Check(SameBytes(File.ReadAllBytes(target), newBytes),
                "commit keeps the verified new executable");
            Check(!File.Exists(transaction.BackupPath) &&
                    !File.Exists(staged),
                "commit removes backup and staged files");
        });
    }

    private static void VerifyBadHashKeepsCurrentVersion()
    {
        RunInTemporaryDirectory(delegate(string root)
        {
            string target = Path.Combine(root, "UsagePeek.exe");
            string staged = Path.Combine(root, "updates", "UsagePeek-1.2.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(staged));
            byte[] oldBytes = ExecutableBytes("old-version");
            File.WriteAllBytes(target, oldBytes);
            File.WriteAllBytes(staged, ExecutableBytes("tampered-version"));

            bool rejected = false;
            try
            {
                UpdateReplacementTransaction transaction =
                    new UpdateReplacementTransaction(staged, target,
                        new string('0', 64), Path.GetDirectoryName(staged));
                transaction.Apply();
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Check(rejected, "a mismatched update hash is rejected");
            Check(SameBytes(File.ReadAllBytes(target), oldBytes),
                "a rejected update leaves the current executable untouched");
        });
    }

    private static byte[] ExecutableBytes(string marker)
    {
        return System.Text.Encoding.UTF8.GetBytes("MZ" + marker);
    }

    private static bool SameBytes(byte[] left, byte[] right)
    {
        if (left == null || right == null || left.Length != right.Length)
        {
            return false;
        }
        for (int index = 0; index < left.Length; index++)
        {
            if (left[index] != right[index])
            {
                return false;
            }
        }
        return true;
    }

    private static void RunInTemporaryDirectory(Action<string> action)
    {
        string root = Path.Combine(Path.GetTempPath(),
            "UsagePeekUpdateQa-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            action(root);
        }
        finally
        {
            try { Directory.Delete(root, true); }
            catch { }
        }
    }

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            Console.WriteLine("PASS " + name);
            return;
        }
        failures++;
        Console.Error.WriteLine("FAIL " + name);
    }
}
