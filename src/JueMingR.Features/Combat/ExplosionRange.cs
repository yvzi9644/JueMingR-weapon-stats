using System;

namespace JueMingR.Features.Combat
{
    public enum ExplosionEffect { None, Demolition, Environment, Scarab }

    // 1.4.6.2 uses the spawned projectile, not the launcher's input ammo.
    // Damage is measured in world pixels at Damage(); demolition compares
    // tile distances against the later, often recentered, kill position.
    public readonly struct ExplosionRange
    {
        public readonly int Width, Height;
        public readonly float RadiusTiles;
        // Per-axis world pixels from projectile center to Kill_ExplodeTiles'
        // raw comparison point. Tile-center conversion belongs to drawing.
        public readonly int OriginOffset;
        public readonly ExplosionEffect Effect;

        private ExplosionRange(int width, float radius = 0, int offset = 0,
            ExplosionEffect effect = ExplosionEffect.Demolition, int height = -1)
        {
            Width = width;
            Height = height < 0 ? width : height;
            RadiusTiles = radius;
            OriginOffset = offset;
            Effect = radius == 0 && effect != ExplosionEffect.Scarab ? ExplosionEffect.None : effect;
        }

        public static ExplosionRange Resolve(int type, int width, int height, bool hostile, bool goodWorld, bool anniversary)
        {
            switch (type)
            {
                case 28: case 37: case 516: case 519: case 1136:
                    return new ExplosionRange(128, 4, -11);
                case 29: case 470: case 637:
                    return new ExplosionRange(250, 7, -5);
                case 1086: case 1087:
                    return new ExplosionRange(280, 9);
                case 108: return new ExplosionRange(260, 10, -5);
                // TNT barrels don't pass Kill_ExplodeTiles' outer test.
                case 1002: return new ExplosionRange(260);
                case 102: return goodWorld && !anniversary ? new ExplosionRange(128, 4, -11) : new ExplosionRange(128);
                case 773: return new ExplosionRange(48, effect: ExplosionEffect.Scarab, height: 96);
                case 30: case 397: case 517: case 588: // Cracked bricks alone are not a blast circle.
                case 75: case 164: case 281: case 930:
                case 133: case 134: case 135: case 338:
                case 776: case 777: case 778: case 803: case 715:
                    return new ExplosionRange(128);
                case 136: case 137: case 138: case 339:
                case 780: case 781: case 782: case 804:
                    return new ExplosionRange(128, 3, -11);
                case 139: case 140: case 141: case 340:
                    return new ExplosionRange(200);
                case 142: case 143: case 144: case 341:
                    return new ExplosionRange(200, 5, -5);
                case 779: case 862: return new ExplosionRange(48);
                case 783: case 863: return new ExplosionRange(48, 3, -11);
                case 793: case 794: case 795: case 808: return new ExplosionRange(250);
                case 796: case 797: case 798: return new ExplosionRange(250, 7, -5);
                // PrepareBombToBlow tests 808 twice. 809 retains its flight
                // box through Damage(); the 50px resize is a later visual.
                case 809: return new ExplosionRange(width, 7, -5, height: height);
                case 784: case 785: case 786: case 805: case 903:
                case 787: case 788: case 789: case 806: case 904:
                case 790: case 791: case 792: case 807: case 905:
                    return new ExplosionRange(48, 3, effect: ExplosionEffect.Environment);
                case 799: case 800: case 801: case 810: case 906:
                    return new ExplosionRange(48, 3.5f, effect: ExplosionEffect.Environment);
                case 910: case 911: case 1077:
                    return new ExplosionRange(type == 1077 ? 0 : 48, 4.2f, effect: ExplosionEffect.Environment);
                case 716: return new ExplosionRange(128, 3);
                case 717: return new ExplosionRange(240);
                case 718: return new ExplosionRange(240, 5);
                case 681: case 616: return new ExplosionRange(80);
                case 448: return new ExplosionRange(112);
                // Only a hostile skeleton rocket expands on its terminal AI tick.
                case 303: return hostile ? new ExplosionRange(128) : default(ExplosionRange);
                default: return default(ExplosionRange);
            }
        }

        // Owner relative to bomb. Both equality branches are significant:
        // exactly 2:1 is diagonal, and a zero component initially points +1.
        public static void ScarabDirection(float ownerX, float ownerY, out int x, out int y)
        {
            x = ownerX > 0 ? -1 : 1;
            y = ownerY > 0 ? -1 : 1;
            if (Math.Abs(ownerX) > 2 * Math.Abs(ownerY)) y = 0;
            else if (Math.Abs(ownerY) > 2 * Math.Abs(ownerX)) x = 0;
        }
    }
}
