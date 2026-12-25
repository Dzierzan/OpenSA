#region Copyright & License Information
/*
 * Copyright The OpenSA Developers (see CREDITS)
 * This file is part of OpenSA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.OpenSA.Traits.Render;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Shows the portrait of the actor under the mouse, or of the single selected actor (or what it is producing).
	public class ActorPortraitWidget : Widget
	{
		readonly World world;
		readonly WorldRenderer worldRenderer;

		[Desc("Production palette whose clicked icons are shown until the selection changes.")]
		public readonly string ProductionPalette = null;

		ActorInfo shownInfo;
		ActorInfo clickedInfo;
		Player clickedOwner;
		int clickedSelectionHash;
		int? cancelledSelectionHash;
		Player shownOwner;
		Sprite sprite;
		PaletteReference palette;

		public string Category { get; private set; }
		public string ActorName { get; private set; }

		[ObjectCreator.UseCtor]
		public ActorPortraitWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);

			if (ProductionPalette == null)
				return;

			// The palette may be created after this widget
			Game.RunAfterTick(() =>
			{
				var palette = Ui.Root.GetOrNull<IndividualProductionPaletteWidget>(ProductionPalette);
				if (palette == null)
					return;

				palette.OnIconClicked += (info, owner) =>
				{
					if (!info.HasTraitInfo<PortraitInfo>())
						return;

					clickedInfo = info;
					clickedOwner = owner;
					clickedSelectionHash = world.Selection.Hash;
				};

				palette.OnProductionCancelled += () =>
				{
					clickedInfo = null;
					cancelledSelectionHash = world.Selection.Hash;
				};
			});
		}

		public override void Tick()
		{
			var (info, owner) = FindActor();
			if (info == shownInfo && owner == shownOwner)
				return;

			shownInfo = info;
			shownOwner = owner;
			sprite = null;
			Category = null;
			ActorName = null;

			if (info == null)
				return;

			var portrait = info.TraitInfo<PortraitInfo>();
			var rsi = info.TraitInfo<RenderSpritesInfo>();
			var animation = new Animation(world, rsi.GetImage(info, owner.Faction.InternalName));
			animation.Play(portrait.Sequence);
			sprite = animation.Image;

			// Use the same palette as the actor itself, so remappable units show their owner's colour
			palette = worldRenderer.Palette(rsi.Palette ?? rsi.PlayerPalette + owner.InternalName);

			Category = FluentProvider.GetMessage(portrait.Category);
			var tooltip = info.TraitInfos<TooltipInfo>().FirstOrDefault();
			ActorName = portrait.ShowName && tooltip != null ? FluentProvider.GetMessage(tooltip.Name) : null;
		}

		(ActorInfo Info, Player Owner) FindActor()
		{
			// The local player's selected producer (colony) wins over hovering
			if (Ui.MouseOverWidget is ViewportControllerWidget && !OwnProducerSelected())
			{
				var hovered = FindHoveredActor();
				if (hovered.Info != null)
					return hovered;
			}

			if (clickedInfo != null)
			{
				if (world.Selection.Hash == clickedSelectionHash)
					return (clickedInfo, clickedOwner);

				clickedInfo = null;
			}

			if (world.Selection.Actors.Count == 1)
			{
				var actor = world.Selection.Actors.First();
				if (actor.IsInWorld && !actor.IsDead)
				{
					var producing = FindProducedActor(actor);
					if (producing != null)
						return (producing, actor.Owner);

					// Stay empty after cancelling production, until the selection changes
					if (world.Selection.Hash == cancelledSelectionHash)
						return (null, null);

					if (actor.Info.HasTraitInfo<PortraitInfo>())
						return (actor.Info, actor.Owner);
				}
			}

			return (null, null);
		}

		bool OwnProducerSelected()
		{
			if (world.Selection.Actors.Count != 1)
				return false;

			var actor = world.Selection.Actors.First();
			return actor.Owner == world.LocalPlayer && actor.IsInWorld && !actor.IsDead
				&& actor.TraitsImplementing<ProductionQueue>().Any();
		}

		// The actor the selected producer is currently building, if it has a portrait
		ActorInfo FindProducedActor(Actor producer)
		{
			// Other players' production stays hidden, except for spectators
			var localPlayer = world.LocalPlayer;
			if (localPlayer != null && !localPlayer.Spectating && producer.Owner != localPlayer)
				return null;

			foreach (var queue in producer.TraitsImplementing<ProductionQueue>())
			{
				if (!queue.Enabled)
					continue;

				var item = queue.AllQueued().FirstOrDefault();
				if (item != null && world.Map.Rules.Actors.TryGetValue(item.Item, out var info) && info.HasTraitInfo<PortraitInfo>())
					return info;
			}

			return null;
		}

		// Matches the actor the world tooltip is shown for
		(ActorInfo Info, Player Owner) FindHoveredActor()
		{
			var cell = worldRenderer.Viewport.ViewToWorld(Viewport.LastMousePos);
			if (!world.Map.Contains(cell) || world.ShroudObscures(cell))
				return (null, null);

			var modifiers = Game.GetModifierKeys();
			var worldPixel = worldRenderer.Viewport.ViewToWorldPx(Viewport.LastMousePos);
			var actor = world.ScreenMap.ActorsAtMouse(worldPixel)
				.Where(a => a.Actor.Info.HasTraitInfo<ITooltipInfo>() && !world.FogObscures(a.Actor))
				.WithHighestSelectionPriority(worldPixel, modifiers);

			if (actor != null)
				return actor.Info.HasTraitInfo<PortraitInfo>() ? (actor.Info, actor.Owner) : (null, null);

			var frozen = world.ScreenMap.FrozenActorsAtMouse(world.RenderPlayer, worldPixel)
				.Where(a => a.TooltipInfo != null && a.IsValid && a.Visible && !a.Hidden)
				.WithHighestSelectionPriority(worldPixel, modifiers);

			if (frozen != null && frozen.Info.HasTraitInfo<PortraitInfo>())
				return (frozen.Info, frozen.Owner);

			return (null, null);
		}

		public override void Draw()
		{
			if (sprite == null)
				return;

			var rb = RenderBounds;
			WidgetUtils.DrawSpriteCentered(sprite, palette, new Vector2(rb.X + rb.Width / 2, rb.Y + rb.Height / 2));
		}
	}
}
