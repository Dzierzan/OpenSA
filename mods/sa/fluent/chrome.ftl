## Metadata
mod-title = OpenSA
mod-windowtitle = OpenSA

## RandomImageLoadScreen
loadscreen-loading = Loading...

## settings.yaml
button-panel-accessibility = Accessibility

## settings-accessibility.yaml
label-videos-section-header = Videos
checkbox-mission-start-video = Play mission start video
checkbox-mission-win-video = Play mission victory video
label-interface-section-header = Interface
checkbox-control-stats = Show control statistics

## hotkeys/game.yaml
hotkey-description-increasegamespeed = Increase game speed
hotkey-description-decreasegamespeed = Decrease game speed

## ingame-menu.yaml
button-ingame-menu-next-mission = Next Mission

## ingame-player.yaml
label-control-stats-production-bonus = Your colonies have { $percent }% faster production
label-control-stats-firepower-bonus = Your units do { $percent }% more damage
label-control-stats-header = You control:
label-control-stats-colonies = of all colonies
label-control-stats-boosters = of all boosters
label-control-stats-units = of all units

## ingame-player.yaml command and stance bars
button-sa-command-bar-attack-move =
    .tooltip = Attack Move
    .tooltipdesc =
    Selected units will move to the desired location
    and attack any enemies they encounter en route.

    Hold <(Ctrl)> while targeting to order an Assault Move
    that attacks any units or structures encountered en route.

    Left-click icon then right-click on target location.

button-sa-command-bar-force-move =
    .tooltip = Force Move
    .tooltipdesc =
    Selected units will move to the desired location
     - Default activity for the target is suppressed
     - Vehicles will attempt to crush enemies at the target location

    Left-click icon then right-click on target.
    Hold <(Alt)> to activate temporarily while commanding units.

button-sa-command-bar-force-attack =
    .tooltip = Force Attack
    .tooltipdesc =
    Selected units will attack the targeted unit or location
     - Default activity for the target is suppressed
     - Allows targeting of own or ally forces

    Left-click icon then right-click on target.
    Hold <(Ctrl)> to activate temporarily while commanding units.

button-sa-command-bar-guard =
    .tooltip = Guard
    .tooltipdesc =
    Selected units will follow the targeted unit.

    Left-click icon then right-click on target unit.

button-sa-command-bar-scatter =
    .tooltip = Scatter
    .tooltipdesc =
    Selected units will stop their current activity
    and move to a nearby location.

    Acts immediately on selected units.

button-sa-command-bar-stop =
    .tooltip = Stop
    .tooltipdesc =
    Selected units will stop their current activity.

    Acts immediately on selected units.

button-sa-command-bar-queue-orders =
    .tooltip = Waypoint Mode
    .tooltipdesc =
    Use Waypoint Mode to give multiple linking commands
    to the selected units. Units will execute the commands
    immediately upon receiving them.

    Left-click icon then give commands in the game world.
    Hold <(Shift)> to activate temporarily while commanding units.

button-sa-stance-bar-attackanything =
    .tooltip = Attack Anything Stance
    .tooltipdesc =
    Set the selected units to Attack Anything stance:
     - Units will attack enemy units and structures on sight
     - Units will pursue attackers across the battlefield

button-sa-stance-bar-defend =
    .tooltip = Defend Stance
    .tooltipdesc =
    Set the selected units to Defend stance:
     - Units will attack enemy units on sight
     - Units will not move or pursue enemies

button-sa-stance-bar-returnfire =
    .tooltip = Return Fire Stance
    .tooltipdesc =
    Set the selected units to Return Fire stance:
     - Units will retaliate against enemies that attack them
     - Units will not move or pursue enemies

button-sa-stance-bar-holdfire =
    .tooltip = Hold Fire Stance
    .tooltipdesc =
    Set the selected units to Hold Fire stance:
     - Units will not fire upon enemies
     - Units will not move or pursue enemies

## ingame-observer.yaml
button-observer-widgets-options = Options (Esc)
label-economy-stats-colonies-header = Colonies
label-combat-stats-killed-header = Killed
label-combat-stats-lost-header = Lost

## mainmenu.yaml
dropdownbutton-sa-news-bg-button = Insect News
label-sa-update-notice-a = You are running an outdated version of OpenSA.
label-sa-update-notice-b = Download the latest version from www.github.com
label-news-release = Release { $version }

## mainmenu-prerelease-notification.yaml
label-mainmenu-prerelease-notification-prompt-title = OpenSA developer preview
label-mainmenu-prerelease-notification-prompt-text-a = This is the pre-alpha build of the OpenSA mod.
label-mainmenu-prerelease-notification-prompt-text-b = Be informed that some features or missions are either missing or incomplete.
label-mainmenu-prerelease-notification-prompt-text-c = Thank you for understanding and enjoy the mod!
button-mainmenu-prerelease-notification-continue = I understand

## missionbrowser.yaml
button-missionbrowser-panel-start-intro-video = Watch Intro
button-missionbrowser-panel-stop-intro-video = Stop Intro
button-missionbrowser-panel-start-logo-video = Watch MKS logo
button-missionbrowser-panel-stop-logo-video = Stop MKS logo
button-missionbrowser-panel-information = Information

## TerrainDebugOverlay
description-terrain-debug-overlay = Toggles the terrain debug overlay.
