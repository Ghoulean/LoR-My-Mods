using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>A method, named by its declaring type and name.</summary>
    internal sealed class MethodSite
    {
        public readonly Type Type;
        public readonly string Method;

        public MethodSite(Type type, string method)
        {
            Type = type;
            Method = method;
        }

        /// <summary>The methods that exist in this build of the game. Missing ones are logged and skipped.</summary>
        public static IEnumerable<MethodInfo> Resolve(IEnumerable<MethodSite> sites)
        {
            return sites
                .Select(site => new { site, method = AccessTools.Method(site.Type, site.Method) })
                .Where(x => x.method != null || Missing(x.site.Type.Name + "." + x.site.Method))
                .Select(x => x.method);
        }

        public static bool Missing(string what)
        {
            Log.Info(what + " not found; skipping (game update?).");
            return false;
        }
    }
}
