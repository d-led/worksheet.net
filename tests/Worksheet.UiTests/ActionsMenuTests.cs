// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Worksheet.Desktop;

namespace Worksheet.UiTests;

/// <summary>
/// The menu a person opens when nothing is on screen: right click on the Dock icon, or click the
/// menu-bar icon. The two show the one list, and every line of it does the one thing it names —
/// including the way to stop an application that keeps running after its window is closed.
/// </summary>
public sealed class ActionsMenuTests
{
    /// <summary>Actions that each remember their own line, so a click can be traced to one of them.</summary>
    private static MenuActions Remembers(List<string> seen) => new(
        ShowWindow: () => seen.Add("Show window"),
        Connect: () => seen.Add("Connect an agent…"),
        Settings: () => seen.Add("Settings…"),
        Manage: () => seen.Add("Projects and topics…"),
        Audit: () => seen.Add("The journal…"),
        OpenDataFolder: () => seen.Add("Open data folder"),
        Quit: () => seen.Add("Stop & Quit"));

    [Fact]
    public void Every_line_does_the_one_thing_it_names()
    {
        var seen = new List<string>();

        foreach (var entry in ActionsMenu.Groups(Remembers(seen)).SelectMany(group => group))
        {
            seen.Clear();

            entry.Act();

            Assert.Equal([entry.Header], seen);
        }
    }

    [Fact]
    public void The_way_to_quit_sits_alone_at_the_bottom()
    {
        var groups = ActionsMenu.Groups(Remembers([]));

        Assert.Equal("Stop & Quit", groups[^1].Single().Header);
    }

    /// <summary>
    /// The Dock's menu is the Dock's, not the application menu bar's — and it shows the lines the
    /// menu-bar icon shows, in the same order, so the two surfaces cannot drift apart.
    /// </summary>
    [AvaloniaFact]
    public void The_dock_shows_the_lines_the_menu_bar_icon_shows()
    {
        var application = Application.Current!;
        var actions = Remembers([]);

        try
        {
            DockHost.Attach(application, actions);

            var dock = NativeDock.GetMenu(application);

            Assert.NotNull(dock);
            Assert.Null(NativeMenu.GetMenu(application));
            Assert.Equal(Headers(ActionsMenu.Of(actions)), Headers(dock));
        }
        finally
        {
            NativeDock.SetMenu(application, null);
        }
    }

    private static IEnumerable<string> Headers(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Select(item => item.Header ?? string.Empty);
}
