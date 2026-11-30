// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Avalonia;
using Avalonia.Controls;

namespace Worksheet.Desktop;

/// <summary>
/// The menu a right click on the Dock icon shows, which macOS asks the application for. The window,
/// the menu-bar icon and the Dock icon are three ways into the application, and the Dock is the one
/// place a person looks to stop it — so it offers the actions the menu-bar icon offers, in the same
/// words, from the one list in <see cref="ActionsMenu"/>.
///
/// Only the macOS backend exports such a menu; elsewhere the property is simply held.
/// </summary>
internal static class DockHost
{
    /// <summary>Puts the menu where the Dock will find it.</summary>
    public static void Attach(Application application, MenuActions actions)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(actions);

        NativeDock.SetMenu(application, ActionsMenu.Of(actions));
    }
}
