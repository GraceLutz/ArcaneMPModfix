using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace ModFixer
{
    /// <summary>Checks whether CurseForge, where the mods are downloaded from, answers this computer.</summary>
    public static class CurseForge
    {
        static readonly string[] Servers = { "https://api.curseforge.com/", "https://edge.forgecdn.net/", "https://mediafilez.forgecdn.net/" };

        public static List<string> NotAnswering()
        {
            Task<bool>[] checks = Servers.Select(s => Task.Run(() => Answers(s))).ToArray();
            Task.WaitAll(checks, 15000);
            return Servers.Where((s, i) => !checks[i].IsCompleted || !checks[i].Result).Select(s => new Uri(s).Host).ToList();
        }

        static bool Answers(string address)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.Timeout = 10000;
                using (request.GetResponse()) return true;
            }
            catch (WebException e)
            {
                var response = e.Response as HttpWebResponse;
                using (response) return response != null && (int)response.StatusCode < 500; // an error page is an answer too, only a server fault counts as unreachable
            }
        }
    }
}
