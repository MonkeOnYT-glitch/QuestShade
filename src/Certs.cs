using System;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace QuestShade
{
    // The .NET inside the game has no list of trusted certificate authorities on Quest, so it calls every secure site "untrusted" (YouTube chat, Kick).
    // This gives it the one the headset itself uses. Sites are still checked as usual, it is never switched off.
    internal static class Certs
    {
        internal static string[] Folders = { "/apex/com.android.conscrypt/cacerts", "/system/etc/security/cacerts" };
        private static readonly object Gate = new object();
        private static X509Certificate2Collection _roots;

        private static X509Certificate2Collection Roots()
        {
            lock (Gate)
            {
                if (_roots != null) return _roots;
                var all = new X509Certificate2Collection(); string from = null;
                foreach (var dir in Folders)
                {
                    try
                    {
                        if (!Directory.Exists(dir)) continue;
                        foreach (var f in Directory.GetFiles(dir))
                        {
                            try
                            {
                                var t = File.ReadAllText(f); int a = t.IndexOf("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal), b = t.IndexOf("-----END CERTIFICATE-----", StringComparison.Ordinal);
                                all.Add(a >= 0 && b > a ? new X509Certificate2(Convert.FromBase64String(t.Substring(a + 27, b - a - 27))) : new X509Certificate2(File.ReadAllBytes(f)));
                            }
                            catch { } // one bad file does not matter
                        }
                        if (all.Count > 0) { from = dir; break; }
                    }
                    catch (Exception e) { Mod.Log.Warning("Certificates: " + dir + ": " + e.Message); }
                }
                Mod.Log.Msg(all.Count > 0 ? $"Certificates: {all.Count} trusted ones from {from}" : "Certificates: no list on this headset, using the built-in check");
                return _roots = all;
            }
        }

        // null = leave the normal check as it is
        private static X509ChainPolicy Policy()
        {
            var r = Roots();
            if (r.Count == 0) return null;
            var p = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            p.CustomTrustStore.AddRange(r);
            return p;
        }

        public static SslClientAuthenticationOptions Options(string host = null)
        {
            var o = new SslClientAuthenticationOptions();
            // PC has its certificates from Windows. The setting itself only exists since .NET 7 (Quest has 8), so it is asked for by name.
            if (Plat.Quest)
            {
                var how = typeof(SslClientAuthenticationOptions).GetProperty("CertificateChainPolicy");
                if (how != null) how.SetValue(o, Policy()); else Mod.Log.Warning("Certificates: this .NET can't take our own list");
            }
            if (host != null) o.TargetHost = host;
            return o;
        }
    }
}
