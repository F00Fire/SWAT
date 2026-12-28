using System.Linq;
using System.Threading;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>The names shown for startup apps in My Preferences.</summary>
    public class StartupNameTests
    {
        [Theory]
        [InlineData("electron.app.Sample Studio", "Sample Studio")]
        [InlineData("Electron.App.Notes", "Notes")]
        [InlineData("electron.app.", "electron.app.")]
        [InlineData("MicrosoftEdgeAutoLaunch_0123456789ABCDEF0123456789ABCDEF", "Microsoft Edge (background start)")]
        [InlineData("MicrosoftEdgeAutoLaunch_not-a-code", "MicrosoftEdgeAutoLaunch_not-a-code")]
        [InlineData("Steam", "Steam")]
        public void Cryptic_names_are_shown_in_plain_words(string raw, string shown)
        {
            Assert.Equal(shown, StartupAppPreference.FriendlyName(raw));
        }

        [Fact]
        public void The_list_is_sorted_by_the_shown_name_and_keeps_the_real_name_for_changes()
        {
            using (var h = new TestHarness())
            {
                foreach (var name in new[] { "electron.app.Zulu", "Mike" })
                {
                    var v = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", name));
                    v.Kind = "String"; v.Data = @"C:\apps\app.exe"; h.Registry.SeedValue(v);
                }
                var prefs = PreferenceCatalog.CreateStartup(h.Services, new StartupReader(h.Registry, h.Files, null, null), CancellationToken.None);
                Assert.Equal(new[] { "Mike", "Zulu" }, prefs.Select(p => p.Title).ToArray());
                Assert.Equal("START.APP/RUN/electron.app.Zulu", prefs[1].Id);
            }
        }
    }
}
