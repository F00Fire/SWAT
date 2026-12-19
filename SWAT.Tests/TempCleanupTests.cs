using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public class TempCleanupTests : IDisposable
    {
        private readonly string _parent;
        private readonly string _root;
        private readonly DateTime _now = DateTime.UtcNow;

        public TempCleanupTests()
        {
            _parent = Path.Combine(Path.GetTempPath(), "swat-clean-" + Guid.NewGuid().ToString("N"));
            _root = Path.Combine(_parent, "Temp");
            Directory.CreateDirectory(_root);
        }

        public void Dispose() { TestHarness.ForceDelete(_parent); }

        private TempCleanupScanner Scanner(string root = null, string parent = null)
        {
            return new TempCleanupScanner(root ?? _root, parent ?? _parent, TimeSpan.FromHours(24), () => _now);
        }

        private string MakeFile(string rel, int ageHours, int size = 100)
        {
            var path = Path.Combine(_root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[size]);
            var t = _now.AddHours(-ageHours);
            File.SetLastWriteTimeUtc(path, t);
            File.SetCreationTimeUtc(path, t);
            return path;
        }

        [Fact]
        public void Old_files_are_deleted_and_recent_files_kept()
        {
            var old = MakeFile("old.tmp", 72, 500);
            var recent = MakeFile("recent.tmp", 1);
            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            Assert.Single(scan.Files);
            Assert.Equal(500, scan.TotalBytes);

            var del = s.Delete(scan, null, CancellationToken.None);
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(recent));
            Assert.Equal(500, del.BytesDeleted);
            Assert.True(Directory.Exists(_root), "root must never be deleted");
        }

        [Fact]
        public void Root_folder_is_never_deleted_even_when_empty_and_old()
        {
            MakeFile("a\\b\\c.tmp", 100);
            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            s.Delete(scan, null, CancellationToken.None);
            Assert.True(Directory.Exists(_root));
        }

        [Fact]
        public void Empty_old_subfolders_are_removed_after_files_are_deleted()
        {
            var f = MakeFile("sub\\inner\\x.tmp", 100);
            var dir = Path.GetDirectoryName(f);
            Directory.SetLastWriteTimeUtc(dir, _now.AddHours(-100));
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(dir), _now.AddHours(-100));
            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            var del = s.Delete(scan, null, CancellationToken.None);
            Assert.True(del.DirectoriesRemoved >= 1);
        }

        [Fact]
        public void Locked_file_is_skipped_and_reported_without_stopping_the_run()
        {
            var locked = MakeFile("locked.tmp", 100);
            var other = MakeFile("other.tmp", 100);
            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var del = s.Delete(scan, null, CancellationToken.None);
                Assert.Single(del.Failed);
                Assert.Equal(locked, del.Failed[0].Target);
                Assert.False(File.Exists(other));
            }
            Assert.True(File.Exists(locked));
        }

        [Fact]
        public void Junctions_are_not_followed_and_their_targets_are_untouched()
        {
            var outside = Path.Combine(_parent, "Outside");
            Directory.CreateDirectory(outside);
            var victim = Path.Combine(outside, "precious.doc");
            File.WriteAllText(victim, "keep me");
            File.SetLastWriteTimeUtc(victim, _now.AddDays(-400));
            File.SetCreationTimeUtc(victim, _now.AddDays(-400));

            var junction = Path.Combine(_root, "link");
            if (!TryCreateJunction(junction, outside)) return; // environment cannot create junctions

            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            s.Delete(scan, null, CancellationToken.None);

            Assert.True(File.Exists(victim), "file behind a junction must never be deleted");
            Assert.Contains(scan.Excluded, e => e.Reason.StartsWith("Link", StringComparison.Ordinal));
        }

        [Fact]
        public void Unicode_and_long_names_are_handled()
        {
            var uni = MakeFile("ünï-文件-тест.tmp", 100);
            var longName = new string('a', 60) + "\\" + new string('b', 60) + "\\file.tmp";
            string longPath = null;
            try { longPath = MakeFile(longName, 100); } catch (PathTooLongException) { }

            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            var del = s.Delete(scan, null, CancellationToken.None);
            Assert.False(File.Exists(uni));
            Assert.DoesNotContain(del.Failed, f => f.Target == uni);
            if (longPath != null) Assert.False(File.Exists(longPath));
        }

        [Fact]
        public void Root_outside_allowed_parent_is_refused()
        {
            var other = Path.Combine(Path.GetTempPath(), "swat-other-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(other);
            try
            {
                var s = Scanner(other, _parent);
                Assert.NotNull(s.Validate());
                File.WriteAllBytes(Path.Combine(other, "x.tmp"), new byte[1]);
                File.SetLastWriteTimeUtc(Path.Combine(other, "x.tmp"), _now.AddDays(-9));
                var scan = s.Scan(CancellationToken.None);
                Assert.Empty(scan.Files);
                var del = s.Delete(new TempScanResult { Files = { new TempCandidate { Path = Path.Combine(other, "x.tmp"), Length = 1 } } }, null, CancellationToken.None);
                Assert.Empty(del.DeletedFiles);
                Assert.True(File.Exists(Path.Combine(other, "x.tmp")));
            }
            finally { TestHarness.ForceDelete(other); }
        }

        [Fact]
        public void Drive_root_unc_and_parent_itself_are_refused()
        {
            Assert.NotNull(new TempCleanupScanner(@"C:\", @"C:\", TimeSpan.FromHours(24)).Validate());
            Assert.NotNull(new TempCleanupScanner(@"\\server\share\temp", @"\\server\share", TimeSpan.FromHours(24)).Validate());
            Assert.NotNull(Scanner(_parent, _parent).Validate());
            Assert.NotNull(Scanner("", _parent).Validate());
        }

        [Fact]
        public void Cancellation_stops_deletion_and_is_reported()
        {
            for (int i = 0; i < 5; i++) MakeFile("f" + i + ".tmp", 100);
            var s = Scanner();
            var scan = s.Scan(CancellationToken.None);
            var cts = new CancellationTokenSource();
            cts.Cancel();
            var del = s.Delete(scan, null, cts.Token);
            Assert.True(del.Cancelled);
            Assert.Empty(del.DeletedFiles);
        }

        [Fact]
        public async System.Threading.Tasks.Task Feature_reports_measured_bytes_and_verifies_deletion()
        {
            MakeFile("one.tmp", 100, 1000);
            MakeFile("two.tmp", 100, 2000);
            using (var h = new TestHarness())
            {
                var f = new CleanTempFeature(h.Services, Scanner());
                var batch = await h.NewEngine().RunAsync(new System.Collections.Generic.List<IFeature> { f }, null, CancellationToken.None);
                var op = batch.Operations[0];
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.True(op.BytesMeasured);
                Assert.Equal(3000, op.BytesAffected);
                Assert.True(op.VerificationPassed);
                Assert.Equal(Reversibility.None.ToString(), op.Reversibility);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task When_every_file_is_locked_the_result_is_Failed_not_Partial()
        {
            var a = MakeFile("locked.tmp", 100);
            using (var h = new TestHarness())
            using (new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var f = new CleanTempFeature(h.Services, Scanner());
                var batch = await h.NewEngine().RunAsync(new System.Collections.Generic.List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, batch.Operations[0].StatusValue);
                Assert.StartsWith("Nothing was deleted", batch.Operations[0].Message);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Detect_never_deletes_anything()
        {
            var p = MakeFile("keep.tmp", 100);
            using (var h = new TestHarness())
            {
                var f = new CleanTempFeature(h.Services, Scanner());
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Available, d.Availability);
                var prev = await f.PreviewAsync(CancellationToken.None);
                Assert.True(prev.IsDestructive);
                Assert.NotNull(prev.ConfirmationText);
                Assert.True(File.Exists(p));
            }
        }

        private static bool TryCreateJunction(string link, string target)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                using (var p = Process.Start(psi)) { p.WaitForExit(10000); }
                return Directory.Exists(link);
            }
            catch { return false; }
        }
    }
}


