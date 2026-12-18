using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Runs work on Unity's main thread for the HTTP threads. Almost nothing in the game (or Unity) is thread-safe,
    /// so every read and write of game state goes through here.
    ///
    /// A job is a step function called once per frame until it returns a result. That lets one tool call span many
    /// frames: wait for the combat animations to finish, wait out the game's input delay, and so on.
    /// </summary>
    internal sealed class MainThread : MonoBehaviour
    {
        private static MainThread _instance;
        private static readonly object Lock = new object();
        private static readonly List<Job> Pending = new List<Job>();
        private static readonly List<Job> PendingEndOfFrame = new List<Job>();

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }
            var go = new GameObject("RuinaMCPDispatcher");
            DontDestroyOnLoad(go);
            SceneObjects.SessionAnchor = go;
            go.hideFlags = HideFlags.HideAndDontSave;
            _instance = go.AddComponent<MainThread>();
        }

        /// <summary>Runs fn once on the main thread and returns its value.</summary>
        public static T Run<T>(Func<T> fn, double timeoutSeconds = 10)
        {
            return Poll(() => new Step<T>(fn()), timeoutSeconds, false);
        }

        /// <summary>
        /// Calls step on the main thread every frame until it returns a step with HasValue. Throws TimeoutException
        /// after timeoutSeconds of real time (the game's timeScale does not matter).
        /// </summary>
        public static T Poll<T>(Func<Step<T>> step, double timeoutSeconds, bool atEndOfFrame = false)
        {
            var job = new Job { TimeoutSeconds = timeoutSeconds };
            T result = default;
            job.Step = () =>
            {
                Step<T> s = step();
                if (s.HasValue)
                {
                    result = s.Value;
                    return true;
                }
                return false;
            };
            lock (Lock)
            {
                (atEndOfFrame ? PendingEndOfFrame : Pending).Add(job);
            }
            // The main thread enforces the timeout; this margin only covers a main thread that has stopped ticking
            // altogether (a long load, or the window being minimized with runInBackground off).
            if (!job.Done.Wait(TimeSpan.FromSeconds(timeoutSeconds + 15)))
            {
                job.Abandoned = true;
                throw new TimeoutException("the game's main thread did not respond (is it loading or frozen?)");
            }
            if (job.Error != null)
            {
                if (job.Error is ToolException || job.Error is TimeoutException)
                {
                    throw job.Error;
                }
                throw new Exception(job.Error.Message, job.Error);
            }
            return result;
        }

        private void Awake()
        {
            // The agent's terminal will usually have focus, not the game. Unity pauses the player loop of an
            // unfocused window unless this is set, which would stall every tool call.
            Application.runInBackground = true;
            StartCoroutine(EndOfFrameLoop());
        }

        private void Update()
        {
            RunJobs(Pending);
            StateWatcher.Tick();
        }

        private IEnumerator EndOfFrameLoop()
        {
            var wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                RunJobs(PendingEndOfFrame);
            }
        }

        private static void RunJobs(List<Job> queue)
        {
            Job[] jobs;
            lock (Lock)
            {
                if (queue.Count == 0)
                {
                    return;
                }
                jobs = queue.ToArray();
            }
            float now = Time.realtimeSinceStartup;
            foreach (Job job in jobs)
            {
                bool finished;
                if (job.Abandoned)
                {
                    finished = true;
                }
                else
                {
                    if (job.Deadline < 0)
                    {
                        job.Deadline = now + (float)job.TimeoutSeconds;
                    }
                    try
                    {
                        finished = job.Step();
                        if (!finished && now > job.Deadline)
                        {
                            job.Error = new TimeoutException("gave up after " + job.TimeoutSeconds + "s");
                            finished = true;
                        }
                    }
                    catch (Exception e)
                    {
                        job.Error = e;
                        finished = true;
                    }
                }
                if (finished)
                {
                    lock (Lock)
                    {
                        queue.Remove(job);
                    }
                    job.Done.Set();
                }
            }
        }

        private sealed class Job
        {
            public Func<bool> Step;
            public double TimeoutSeconds;
            public float Deadline = -1;
            public volatile bool Abandoned;
            public Exception Error;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }
    }

    internal readonly struct Step<T>
    {
        public readonly bool HasValue;
        public readonly T Value;

        public Step(T value)
        {
            HasValue = true;
            Value = value;
        }

        public static Step<T> Wait
        {
            get
            {
                return default;
            }
        }
    }
}
