using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using Terraria;

namespace JueMingR.TerrariaHost.Blueprint
{
    // Only the ordered MethodDef keys from dynamic discovery on Steam 1.4.6.2.
    // A key identifies one exact overload within that module. Never sort these:
    // tiny setters must be instrumented before callers can inline them.
    internal static class BlueprintWorldChangeTargets
    {
        private const string Sha256 = "B328576BADF48C4247D2C841DBCE2C69F768D5E85491D21F72FC36C2D2D3BB01";

        internal static List<MethodInfo> TryResolve(Module module)
        {
            // This is an optimization, never an admission gate. Resolve the
            // entire sequence before returning any writer for installation.
            // The build manifest describes the compiler input, not this game.
            try
            {
                if (module.ModuleVersionId != new Guid("3d2a3ada-2fcf-4148-8465-7f069019472b") ||
                    module != typeof(Main).Module || String.IsNullOrEmpty(module.Assembly.Location) ||
                    !String.Equals(module.FullyQualifiedName, module.Assembly.Location, StringComparison.OrdinalIgnoreCase)) return null;
                AssemblyIdentity.VerifyFileHash(module.Assembly.Location, Sha256);
                var tokens = OrderedTokens();
                var methods = new List<MethodInfo>(tokens.Length);
                foreach (int token in tokens)
                {
                    var method = module.ResolveMethod(token) as MethodInfo;
                    if (method == null || method.Module != module || method.MetadataToken != token ||
                        method.ContainsGenericParameters || method.GetMethodBody() == null) return null;
                    methods.Add(method);
                }
                return methods;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                e is SecurityException || e is CryptographicException || e is ArgumentException || e is BadImageFormatException ||
                e is TypeLoadException || e is MissingMemberException || e is NotSupportedException || e is InvalidOperationException)
            {
                return null;
            }
        }

        // Keep this allocation local to installation. Regenerate only from
        // PatchOrder, then compare the full sequence in the native CPU probe.
        private static int[] OrderedTokens()
        {
            return new[]
            {
                0x06000c6c, 0x06000c5e, 0x06000c62, 0x06000c68, 0x06000c6a, 0x06000c60, 0x06000c64, 0x06000c66,
                0x06000c5c, 0x06000c3b, 0x06000c48, 0x06000c5a, 0x06000c6e, 0x06000c56, 0x06000c58, 0x06000c3d,
                0x06000c3f, 0x06000c41, 0x06000c2e, 0x06000c26, 0x06000c28, 0x06000c27, 0x06000c77, 0x06000c29,
                0x06000c2a, 0x06000c31, 0x06000c32, 0x06000c50, 0x06000c52, 0x06000c54, 0x06000c78, 0x06000c70,
                0x06000c71, 0x06000c72, 0x06000c7a, 0x06000c75, 0x06000c7b, 0x06000c76, 0x0600139c, 0x06001394,
                0x0600139b, 0x06001398, 0x06001365, 0x06001361, 0x06001357, 0x0600135c, 0x0600135e, 0x06001364,
                0x0600128a, 0x0600130e, 0x060012ff, 0x060012a7, 0x06001243, 0x060012f3, 0x0600130d, 0x060012d1,
                0x060012d2, 0x060012b1, 0x060012fe, 0x0600130c, 0x060012b3, 0x060012b5, 0x060012b7, 0x060012b9,
                0x06001318, 0x0600131f, 0x060012c1, 0x060012e4, 0x060012d7, 0x0600132c, 0x060012dd, 0x06001285,
                0x0600128c, 0x060012d0, 0x060012c0, 0x060012bc, 0x0600130a, 0x0600130b, 0x06001320, 0x0600132d,
                0x060012d8, 0x060012a6, 0x060012c2, 0x060012f4, 0x060012f9, 0x06000264, 0x06001368, 0x06000235,
                0x06001366, 0x06001362, 0x06001360, 0x0600135d, 0x0600144e, 0x0600144f, 0x06001432, 0x0600026d,
                0x0600026f, 0x06000256, 0x060012a3, 0x060012ed, 0x060012dc, 0x060012e7, 0x060012e6, 0x060012a5,
                0x060012ce, 0x06001333, 0x06001332, 0x06001331, 0x06001329, 0x06001326, 0x0600144b, 0x0600144a,
                0x0600144d, 0x0600133d, 0x060014be, 0x06001448, 0x06001447, 0x0600136b, 0x06001401, 0x0600134d,
                0x0600134e, 0x06001438, 0x06001348, 0x06001349, 0x0600134f, 0x06001350, 0x06001351, 0x06001352,
                0x06001437, 0x06001353, 0x06001354, 0x0600112b, 0x0600137f, 0x0600137d, 0x0600137c, 0x0600137b,
                0x0600137a, 0x06001275, 0x06001244, 0x06001301, 0x06001304, 0x06001343, 0x06001344, 0x06001274,
                0x060012ad, 0x060012ae, 0x060012b0, 0x060012af, 0x060012d4, 0x0600133c, 0x0600133a, 0x0600133b,
                0x06001339, 0x06001402, 0x0600140b, 0x060014bf, 0x0600142b, 0x0600142f, 0x0600112a, 0x06000237,
                0x0600023b, 0x06000232, 0x0600023e, 0x06000234, 0x060012cb, 0x06001311, 0x060013fd, 0x0600133e,
                0x06001359, 0x060012e0, 0x06001312, 0x060012c3, 0x060013ea, 0x060013f8, 0x060013df, 0x06001147,
                0x0600114b, 0x06001148, 0x0600114c, 0x06001145, 0x06001146, 0x0600114a, 0x06001149, 0x06001144,
                0x06001143, 0x060013ef, 0x060013fc, 0x06001371, 0x06001337, 0x06001336, 0x060012ea, 0x060012fa,
                0x060012fb, 0x060012fc, 0x0600125f, 0x0600127d, 0x0600127e, 0x06001288, 0x06001289, 0x0600121e,
                0x06001230, 0x06001237, 0x060011ea, 0x06001162, 0x06001183, 0x06001197, 0x06001131, 0x06001133,
                0x06001135, 0x0600025e, 0x0600113a, 0x06001151, 0x06001152, 0x0600022d, 0x06000238, 0x06000b7a,
                0x06000b9b, 0x06000b33, 0x06000b35, 0x06000a6f, 0x06000aa3, 0x06000ab7, 0x06000ab8, 0x06000ab9,
                0x06000aba, 0x060000ad, 0x06000a2a, 0x0600097a, 0x0600097b, 0x060009a0, 0x06000943, 0x0600069b,
                0x060006d8, 0x0600067d, 0x060005f4, 0x060005f5, 0x06000501, 0x06000457, 0x060003a8, 0x06000441,
                0x060000ae, 0x06000268, 0x0600024f, 0x060002e4, 0x060028a8, 0x06003335, 0x0600333b, 0x060018c9,
                0x060018ca, 0x0600419b, 0x0600432c,
            };
        }
    }
}
