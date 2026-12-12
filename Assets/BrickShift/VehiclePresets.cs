using System;
using UnityEngine;

namespace BrickShift
{
    internal enum VehiclePreset { Van, Racer, Patrol }

    static class VehiclePresets
    {
        public static VehicleAssembly Create(VehiclePreset preset)
        {
            var builder = new Builder();
            switch (preset)
            {
                case VehiclePreset.Van:
                    Van(builder);
                    break;
                case VehiclePreset.Racer:
                    Racer(builder);
                    break;
                case VehiclePreset.Patrol:
                    Patrol(builder);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(preset));
            }
            return builder.Assembly;
        }

        static void Van(Builder b)
        {
            b.Chassis(PartKind.Axle, PartKind.GravelWheel, 3.5f);
            for (int side = -1; side <= 1; side += 2)
            {
                b.Put(PartKind.Plate26, side, 1, -2, side > 0 ? PartPaint.Green : PartPaint.Silver);
                b.Put(PartKind.Plate24, side, 1, 3, PartPaint.Red);
                float x = side * 1.5f;
                b.Put(PartKind.Brick16, x, 2, -1, PartPaint.Black);
                b.Put(PartKind.Beam, x, 2, 3, PartPaint.Silver);
                b.Put(PartKind.Brick13, x, 5, -2.5f, PartPaint.Black);
                b.Put(PartKind.Beam, x, 5, 0, PartPaint.Smoke);
                b.Put(PartKind.Brick, x, 5, 1.5f, side > 0 ? PartPaint.Cyan : PartPaint.Black);
                b.Put(PartKind.Beam, x, 5, 3, PartPaint.Orange);
            }
            b.Put(PartKind.Brick14, 0, 2, -4.5f, PartPaint.Black, 1);
            b.Put(PartKind.Brick14, 0, 5, -4.5f, PartPaint.Black, 1);
            b.Put(PartKind.Brick22, 0, 2, 3, PartPaint.Silver);
            b.Put(PartKind.Slope22, 0, 5, 3, PartPaint.Smoke);
            b.Put(PartKind.Plate14, 0, 2, 4.5f, PartPaint.Yellow, 1);
            for (int side = -1; side <= 1; side += 2)
            {
                var grille = b.Put(PartKind.SideBrick12, side, 3, 4.5f, PartPaint.Black);
                b.Lamp(grille, side > 0 ? 1 : 0, PartPaint.Yellow);
                b.Put(PartKind.Plate26, side, 8, -2, PartPaint.Silver);
                b.Put(PartKind.Plate23, side, 8, 2.5f, PartPaint.Silver);
            }
        }

        static void Racer(Builder b)
        {
            b.Chassis(PartKind.PowerAxle, PartKind.SlickWheel, 2.5f);
            b.Put(PartKind.Plate24, 0, 1, -3, PartPaint.Orange, 1);
            b.Put(PartKind.Plate24, 0, 1, 3, PartPaint.Orange);
            b.Put(PartKind.Seat, 0, 1, 0, PartPaint.Silver);
            b.Put(PartKind.Plate14, 0, 2, 4.5f, PartPaint.Black, 1);
            b.Put(PartKind.Curved22, 0, 3, 4, PartPaint.Orange);
            b.Put(PartKind.RoundPlate22, 0, 2, -3, PartPaint.Silver);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 1.5f;
                b.Put(PartKind.Plate14, x, 1, 0, PartPaint.Black);
                b.Put(PartKind.Tile14, x, 2, 0, PartPaint.White);
                b.Put(PartKind.Brick, x, 2, -3.5f, PartPaint.Black);
                b.Put(PartKind.RoundPlate11, x, 3, 4.5f, PartPaint.Yellow);
            }
            b.Put(PartKind.Plate26, 0, 5, -3, PartPaint.Orange, 1);
        }

        static void Patrol(Builder b)
        {
            b.Chassis(PartKind.PowerAxle, PartKind.OffroadWheel, 3.5f);
            for (int side = -1; side <= 1; side += 2)
            {
                b.Put(PartKind.Plate26, side, 1, -1, PartPaint.Silver);
                b.Put(PartKind.Plate23, side, 1, 3.5f, PartPaint.Navy);
                float x = side * 1.5f;
                b.Put(PartKind.Brick16, x, 2, -1, PartPaint.White);
                b.Put(PartKind.Beam, x, 2, 3, PartPaint.White);
                b.Put(PartKind.Brick, x, 5, -3.5f, PartPaint.Navy);
                b.Put(PartKind.Brick, x, 5, 1.5f, PartPaint.Navy);
                b.Put(PartKind.Plate16, x, 8, -1, PartPaint.White);
                var headlight = b.Put(PartKind.SideBrick12, side, 2, 4.5f, PartPaint.Silver);
                b.Lamp(headlight, side > 0 ? 1 : 0, PartPaint.Yellow);
            }
            b.Put(PartKind.Brick22, 0, 2, -3, PartPaint.Navy);
            b.Put(PartKind.Seat, 0, 2, -1, PartPaint.Yellow);
            b.Put(PartKind.Brick22, 0, 2, 1, PartPaint.Navy);
            b.Put(PartKind.Brick22, 0, 2, 3, PartPaint.Navy);
            b.Put(PartKind.Slope22, 0, 5, 1, PartPaint.Cyan);
            b.Put(PartKind.Tile22, 0, 5, 3, PartPaint.Navy);
            b.Put(PartKind.Plate14, 0, 0, 4.5f, PartPaint.Black, 1);
            b.Put(PartKind.Plate14, 0, 9, -3.5f, PartPaint.White, 1);
            b.Put(PartKind.Plate14, 0, 9, 1.5f, PartPaint.White, 1);
            for (int i = 0; i < 4; i++)
                b.Put(PartKind.RoundPlate11, i - 1.5f, 10, 1.5f, PartPaint.Cyan);
        }

        sealed class Builder
        {
            public readonly VehicleAssembly Assembly = new();

            public VehiclePart Put(PartKind kind, float x, int bottom, float z, PartPaint paint, int turn = 0)
            {
                PartSpec spec = PartSpec.Catalog[(int)kind];
                Vector3 center = new(x * PartSpec.Stud, bottom * PartSpec.Plate - spec.Bounds.min.y, z * PartSpec.Stud);
                return Place(Assembly.NewPart(kind, paint: paint).At(center, Quaternion.Euler(0, turn * 90, 0)));
            }

            public void Chassis(PartKind axleKind, PartKind wheelKind, float axleZ)
            {
                Put(PartKind.Chassis, 0, 0, 0, PartPaint.Black);
                PartSpec tire = PartSpec.Catalog[(int)wheelKind];
                for (int end = -1; end <= 1; end += 2)
                {
                    VehiclePart axle = Put(axleKind, 0, -1, axleZ * end, PartPaint.Black);
                    float wheelX = axle.Spec.Bounds.extents.x + PartSpec.PinReach + tire.TireWidth / 2 - .05f;
                    WheelRole role = end > 0 ? WheelRole.Steering : WheelRole.Driven;
                    for (int side = -1; side <= 1; side += 2)
                        Place(Assembly.NewPart(wheelKind, role).At(
                            axle.Position + Vector3.right * (wheelX * side), Quaternion.identity));
                }
            }

            public void Lamp(VehiclePart support, int stud, PartPaint paint)
            {
                for (int i = 0; i < support.Spec.Mounts.Count; i++)
                {
                    Mount mount = support.WorldMount(i);
                    if (mount.Kind != MountKind.Stud || mount.Normal.z < .99f || stud-- != 0) continue;
                    Place(Assembly.NewPart(PartKind.RoundPlate11, paint: paint).At(
                        mount.Position + mount.Normal * (PartSpec.Plate / 2), Quaternion.Euler(90, 0, 0)));
                    return;
                }
                throw new InvalidOperationException("The lamp requires a front-facing stud.");
            }

            VehiclePart Place(VehiclePart part)
            {
                if (!Assembly.Place(part))
                    throw new InvalidOperationException($"Preset part {part.Kind} at {part.Position} cannot connect.");
                return part;
            }
        }
    }
}
