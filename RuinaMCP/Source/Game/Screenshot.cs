using UnityEngine;

namespace RuinaMCP.Game
{
    internal static class Screenshot
    {
        /// <summary>
        /// Captures the screen as a JPEG no wider than maxWidth. Call from an end-of-frame job: ScreenCapture only
        /// returns a complete frame after rendering has finished.
        /// </summary>
        public static byte[] CaptureJpeg(int maxWidth)
        {
            Texture2D full = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                int width = full.width;
                int height = full.height;
                if (width > maxWidth)
                {
                    height = Mathf.Max(1, Mathf.RoundToInt(height * (maxWidth / (float)width)));
                    width = maxWidth;
                }

                RenderTexture rt = RenderTexture.GetTemporary(width, height, 0);
                RenderTexture previous = RenderTexture.active;
                var scaled = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    Graphics.Blit(full, rt);
                    RenderTexture.active = rt;
                    scaled.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    scaled.Apply();
                    return scaled.EncodeToJPG(80);
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(rt);
                    Object.Destroy(scaled);
                }
            }
            finally
            {
                Object.Destroy(full);
            }
        }
    }
}
