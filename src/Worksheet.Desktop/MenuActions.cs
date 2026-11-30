// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Worksheet.Desktop;

/// <summary>
/// What the application offers while no window is on screen, passed as one thing rather than seven
/// arguments in a row. The menu-bar icon and the Dock icon show the same list built from it.
/// </summary>
internal sealed record MenuActions(
    Action ShowWindow,
    Action Connect,
    Action Settings,
    Action Manage,
    Action Audit,
    Action OpenDataFolder,
    Action Quit);
