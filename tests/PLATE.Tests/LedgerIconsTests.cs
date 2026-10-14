using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The mod's own tooltip tiles: every file the icon table names is in the repository's
    /// assets/tooltip-icons/, which the deploy and the release copy beside the plugin. A
    /// missing one would not fail anywhere — the icon would quietly be a glyph again.
    /// </summary>
    public class LedgerIconsTests
    {
        private static string Assets([CallerFilePath] string here = "")
        {
            var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here) ?? "", "..", ".."));
            return Path.Combine(repo, "assets", "tooltip-icons");
        }

        [Fact]
        public void Every_tile_the_table_names_is_in_the_assets()
        {
            var files = LedgerIcons.Sources.Values
                .Where(s => s.StartsWith("file:", StringComparison.Ordinal))
                .Select(s => s.Substring("file:".Length))
                .ToList();

            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                Assert.True(File.Exists(Path.Combine(Assets(), file)), file + " is not in " + Assets());
            }
        }

        /// <summary>Each icon the formatter can ask for has a picture in the table, the
        /// lethal mark and the debuffs included.</summary>
        [Fact]
        public void Every_icon_the_formatter_asks_for_has_a_source()
        {
            var asked = LedgerEffects.Order.Select(LedgerStyle.IconOf).Concat(new[]
            {
                LedgerStyle.LethalIcon, LedgerStyle.HeldIcon, LedgerStyle.PiercedIcon,
                LedgerStyle.OverflowOutIcon, LedgerStyle.OverflowInIcon, LedgerStyle.OrganIcon,
                LedgerStyle.BluntIcon, LedgerStyle.EnergyIcon,
            });

            foreach (var icon in asked)
            {
                Assert.True(LedgerIcons.Sources.ContainsKey(icon), icon + " has no source");
            }
        }
    }
}
