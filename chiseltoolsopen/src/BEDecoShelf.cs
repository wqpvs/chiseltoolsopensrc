using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace chiseltools.src
{
    // Vanilla shelves moved to the free placement "Display" behaviors in 1.23, so BlockEntityShelf no longer has
    // a slot inventory to build on. This keeps the four quadrant shelf (8 slots, same "inventory" tree layout), so
    // the block's selection boxes and shelves that were already placed keep working.
    public class BEDecoShelf : BlockEntityDisplay
    {
        private const int slotCount = 8;

        private readonly InventoryGeneric inv;

        public override InventoryBase Inventory => inv;

        public override string InventoryClassName => "shelf";

        public override string AttributeTransformCode => "onshelfTransform";

        public BEDecoShelf()
        {
            inv = new InventoryGeneric(slotCount, "shelf-0", null, (id, inv) => new ItemSlotDisplay(inv, "shelf"));
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            inv.OnAcquireTransitionSpeed += Inv_OnAcquireTransitionSpeed;
        }

        private float Inv_OnAcquireTransitionSpeed(EnumTransitionType transType, ItemStack stack, float baseMul)
        {
            if (transType is EnumTransitionType.Dry or EnumTransitionType.Melt)
            {
                return container.Room?.ExitCount == 0 ? 8f : 2f;
            }
            if (Api == null) return 0;

            return transType == EnumTransitionType.Ripen ? GetRipenRate() : 1;
        }

        private float GetRipenRate()
        {
            return GameMath.Clamp((1 - container.GetPerishRate() - 0.5f) * 3, 0, 1);
        }

        public bool OnInteract(IPlayer byPlayer, BlockSelection blockSel)
        {
            ItemSlot slot = byPlayer.InventoryManager.ActiveHotbarSlot;

            if (TryUse(byPlayer, blockSel)) return true;
            else if (slot.Empty) return TryTake(byPlayer, blockSel);
            else if (BlockEntityShelf.GetShelvableLayout(slot.Itemstack) != null) return TryPut(byPlayer, blockSel);

            return false;
        }

        // Layout of the items already standing in the selected quadrant, null if there are none
        private EnumShelvableLayout? GetPlacedLayout(bool up, bool left)
        {
            var layout = BlockEntityShelf.GetShelvableLayout(inv[up ? 4 : 0].Itemstack);
            if (layout is not EnumShelvableLayout.SingleCenter && !left)
            {
                layout = BlockEntityShelf.GetShelvableLayout(inv[up ? 6 : 2].Itemstack);
            }
            return layout;
        }

        private static int GetStartSlot(bool up, bool left, EnumShelvableLayout? layout)
        {
            return (up ? 4 : 0) + (layout is EnumShelvableLayout.SingleCenter || left ? 0 : 2);
        }

        private bool TryUse(IPlayer player, BlockSelection blockSel)
        {
            if (player.Entity.Controls.ShiftKey) return false;

            bool up = blockSel.SelectionBoxIndex > 1;
            bool left = (blockSel.SelectionBoxIndex % 2) == 0;
            var layout = GetPlacedLayout(up, left);

            int start = GetStartSlot(up, left, layout);
            int end = start + (layout is EnumShelvableLayout.Halves or EnumShelvableLayout.SingleCenter ? 1 : 2);

            for (int i = end - 1; i >= start; i--)
            {
                var collIci = inv[i].Itemstack?.Collectible.GetCollectibleInterface<IContainedInteractable>();
                if (collIci != null && collIci.OnContainedInteractStart(this, inv[i], player, blockSel))
                {
                    MarkDirty();
                    return true;
                }
            }

            return false;
        }

        private bool TryPut(IPlayer byPlayer, BlockSelection blockSel)
        {
            var heldSlot = byPlayer.InventoryManager.ActiveHotbarSlot;

            bool up = blockSel.SelectionBoxIndex > 1;
            bool left = (blockSel.SelectionBoxIndex % 2) == 0;

            int filledSlots = 0;
            var layout = BlockEntityShelf.GetShelvableLayout(heldSlot.Itemstack);

            int start = GetStartSlot(up, left, layout);
            int end = start + (layout is EnumShelvableLayout.SingleCenter ? 4 : 2);

            if (layout is EnumShelvableLayout.Halves or EnumShelvableLayout.SingleCenter)
            {
                for (int i = start; i < end; i++)
                {
                    if (inv[i].Empty) continue;

                    var placedLayout = BlockEntityShelf.GetShelvableLayout(inv[i].Itemstack);
                    filledSlots += placedLayout is EnumShelvableLayout.SingleCenter ? 4 : placedLayout is EnumShelvableLayout.Halves ? 2 : 1;
                }
            }

            if (filledSlots > 0 && filledSlots < (layout is EnumShelvableLayout.SingleCenter ? 4 : 2))
            {
                (Api as ICoreClientAPI)?.TriggerIngameError(this, "needsmorespace", Lang.Get("shelfhelp-needsmorespace-error"));
                return false;
            }

            if (layout is not EnumShelvableLayout.SingleCenter) layout = GetPlacedLayout(up, left);

            start = GetStartSlot(up, left, layout);
            end = start + (layout is EnumShelvableLayout.Halves or EnumShelvableLayout.SingleCenter ? 1 : 2);

            for (int i = start; i < end; i++)
            {
                if (!inv[i].Empty) continue;

                int moved = heldSlot.TryPutInto(Api.World, inv[i]);
                MarkDirty();
                (Api as ICoreClientAPI)?.World.Player.TriggerFpAnimation(EnumHandInteract.HeldItemInteract);

                if (moved > 0)
                {
                    Api.World.PlaySoundAt(inv[i].Itemstack?.Block?.Sounds?.Place ?? GlobalConstants.DefaultBuildSound, byPlayer.Entity, byPlayer);
                    Api.World.Logger.Audit("{0} Put 1x{1} into Shelf at {2}.",
                        byPlayer.PlayerName,
                        inv[i].Itemstack?.Collectible.Code,
                        Pos
                    );
                    return true;
                }

                return false;
            }

            (Api as ICoreClientAPI)?.TriggerIngameError(this, "shelffull", Lang.Get("shelfhelp-shelffull-error"));
            return false;
        }

        private bool TryTake(IPlayer byPlayer, BlockSelection blockSel)
        {
            bool up = blockSel.SelectionBoxIndex > 1;
            bool left = (blockSel.SelectionBoxIndex % 2) == 0;
            var layout = GetPlacedLayout(up, left);

            int start = GetStartSlot(up, left, layout);
            int end = start + (layout is EnumShelvableLayout.SingleCenter ? 4 : 2);

            for (int i = end - 1; i >= start; i--)
            {
                if (inv[i].Empty) continue;

                ItemStack stack = inv[i].TakeOut(1);
                AssetLocation code = stack.Collectible.Code;
                if (byPlayer.InventoryManager.TryGiveItemstack(stack))
                {
                    Api.World.PlaySoundAt(stack.Block?.Sounds?.Place ?? GlobalConstants.DefaultBuildSound, byPlayer.Entity, byPlayer);
                }

                if (stack.StackSize > 0)
                {
                    Api.World.SpawnItemEntity(stack, Pos);
                }

                Api.World.Logger.Audit("{0} Took 1x{1} from Shelf at {2}.", byPlayer.PlayerName, code, Pos);
                (Api as ICoreClientAPI)?.World.Player.TriggerFpAnimation(EnumHandInteract.HeldItemInteract);
                MarkDirty();
                return true;
            }

            return false;
        }

        protected override float[][] genTransformationMatrices()
        {
            float[][] matrices = new float[slotCount][];
            for (int i = 0; i < slotCount; i++)
            {
                var layout = BlockEntityShelf.GetShelvableLayout(inv[i].Itemstack);

                float x = i % 4 >= 2 ? 0.75f : 0.25f;
                float y = i >= 4 ? 0.625f : 0.125f;
                float z = i % 2 == 0 ? 0.25f : 0.625f;

                if (i % 4 == 0 && layout is EnumShelvableLayout.SingleCenter) x = 0.5f;
                if (i % 2 == 0 && layout is (EnumShelvableLayout.Halves or EnumShelvableLayout.SingleCenter)) z = 0.4f;

                matrices[i] = new Matrixf()
                    .Translate(0.5f, 0, 0.5f)
                    .RotateYDeg(Block.Shape.rotateY)
                    .Translate(x - 0.5f, y, z - 0.5f)
                    .Translate(-0.5f, 0, -0.5f)
                    .Values;
            }
            return matrices;
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            RedrawAfterReceivingTreeAttributes(worldForResolving);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder sb)
        {
            base.GetBlockInfo(forPlayer, sb);

            float ripenRate = GetRipenRate();
            if (ripenRate > 0)
            {
                sb.Append(Lang.Get("Suitable spot for food ripening."));
            }

            sb.AppendLine();

            bool up = forPlayer.CurrentBlockSelection != null && forPlayer.CurrentBlockSelection.SelectionBoxIndex > 1;

            for (int j = 3; j >= 0; j--)
            {
                int i = j + (up ? 4 : 0);
                i ^= 2;   //Display shelf contents text for items from left-to-right, not right-to-left

                if (inv[i].Empty) continue;

                ItemStack stack = inv[i].Itemstack;
                var transitionableProps = stack.Collectible.GetTransitionableProperties(Api.World, stack, forPlayer.Entity);

                if (transitionableProps != null && transitionableProps.Length > 0)
                {
                    sb.Append(BlockEntityShelf.PerishableInfoCompact(Api, inv[i], ripenRate));
                }
                else
                {
                    sb.AppendLine(stack.Collectible.GetCollectibleInterface<IContainedCustomName>()?.GetContainedInfo(inv[i]) ?? stack.GetName());
                }
            }
        }
    }
}
