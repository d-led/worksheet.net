// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Avalonia.Controls;

namespace Worksheet.Desktop;

/// <summary>One line either menu offers: the words a person reads, and what saying them does.</summary>
internal sealed record MenuEntry(string Header, Action Act);

/// <summary>
/// The one list of what can be done without a window, so the menu-bar icon and the Dock icon can
/// never disagree about it. It is deliberately short, and holds only what is safe blind: how to
/// connect an agent, the settings, the catalogue, the folder the journal lives in, and the one way
/// to quit.
///
/// Undo and redo are deliberately *not* here. They change the day, and the day is not on screen:
/// a compensating change taken blind is a change nobody can see the effect of.
/// </summary>
internal static class ActionsMenu
{
    /// <summary>The lines, grouped as both surfaces draw them — a line between the groups.</summary>
    public static IReadOnlyList<MenuEntry[]> Groups(MenuActions actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        return
        [
            [new MenuEntry("Show window", actions.ShowWindow)],
            [
                new MenuEntry("Connect an agent…", actions.Connect),
                new MenuEntry("Projects and topics…", actions.Manage),
                new MenuEntry("Settings…", actions.Settings),
                new MenuEntry("Open data folder", actions.OpenDataFolder),
                new MenuEntry("The journal…", actions.Audit),
            ],
            [new MenuEntry("Stop & Quit", actions.Quit)],
        ];
    }

    /// <summary>The same lines as a platform menu, which is what the menu-bar and Dock icons take.</summary>
    public static NativeMenu Of(MenuActions actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        var menu = new NativeMenu();

        foreach (var group in Groups(actions))
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
            }

            foreach (var entry in group)
            {
                menu.Items.Add(Item(entry));
            }
        }

        return menu;
    }

    private static NativeMenuItem Item(MenuEntry entry)
    {
        var item = new NativeMenuItem(entry.Header);
        item.Click += (_, _) => entry.Act();
        return item;
    }
}
