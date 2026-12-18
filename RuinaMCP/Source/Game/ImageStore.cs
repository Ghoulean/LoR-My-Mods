using System;
using System.Collections.Generic;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Screenshots kept for get_image, by id: fast_forward_story captures the illustrations it passes and returns
    /// their ids, so its result stays text and the agent fetches only the images it wants. Kept in memory for this
    /// game session; the oldest go first past MaxImages.
    /// </summary>
    internal static class ImageStore
    {
        private const int MaxImages = 100;

        private static readonly object Lock = new object();
        private static readonly Dictionary<string, byte[]> Images = new Dictionary<string, byte[]>();
        private static readonly Queue<string> Order = new Queue<string>();

        public static string Add(byte[] jpeg)
        {
            string id = Guid.NewGuid().ToString("N");
            lock (Lock)
            {
                Images[id] = jpeg;
                Order.Enqueue(id);
                while (Order.Count > MaxImages)
                {
                    Images.Remove(Order.Dequeue());
                }
            }
            return id;
        }

        /// <summary>Whether any image is kept, so tools_now lists get_image only when it has something to show.</summary>
        public static bool Any
        {
            get
            {
                lock (Lock)
                {
                    return Images.Count > 0;
                }
            }
        }

        public static byte[] Get(string id)
        {
            lock (Lock)
            {
                return id != null && Images.TryGetValue(id, out byte[] jpeg) ? jpeg : null;
            }
        }
    }
}
