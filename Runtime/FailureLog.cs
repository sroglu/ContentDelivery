using System;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Errors that a game can cause in every frame, because it asks again for what does not come. <see cref="GrowingPause{TKey}"/>
    /// decides how often each of them is told. They have no stack of Unity: at the end of a load it does not show who has asked.
    /// </summary>
    internal sealed class FailureLog<TKey>
    {
        private readonly GrowingPause<TKey> _pause = new GrowingPause<TKey>();

        /// <param name="text">Only called when it is told: the text of an exception with its stack takes time to make.</param>
        public void Tell(TKey key, Func<string> text)
        {
            if (!_pause.IsOver(key, Time.realtimeSinceStartupAsDouble, out int silent)) return;
            string told = "[ContentDelivery] " + text();
            if (silent > 0)
            {
                int endOfLine = told.IndexOf('\n'); // the first line is the one that a console shows
                told = told.Insert(endOfLine < 0 ? told.Length : endOfLine, $" (+{silent} since this was last said)");
            }
            Debug.LogFormat(LogType.Error, LogOption.NoStacktrace, null, "{0}", told);
        }

        /// <summary>
        /// It was told a moment ago. Then this is one more time without a word, and it is not worth another try. When it is
        /// false, <see cref="Tell"/> has a word for the next try.
        /// </summary>
        public bool IsSilent(TKey key) => _pause.IsSilent(key, Time.realtimeSinceStartupAsDouble);

        /// <summary>It works now.</summary>
        public void Forget(TKey key) => _pause.Forget(key);

        public void Clear() => _pause.Clear();
    }
}
