using System.Collections.Generic;

namespace Timeline.WorldRecording.StateCapturers
{
    // Finds the keyframe that comes after a given time.
    // Playback nearly always moves forward a little each frame, so the last answer (or the one after it) is usually right.
    // Scrubbing falls back to a binary search. Neither allocates, unlike foreach over a SortedList.
    internal struct FrameCursor
    {
        private int last;

        // Index of the first frame with a time greater than sceneTime, or frames.Count if there is none.
        // The frame before it (if any) is the previous frame.
        public int FindNext<T>(SortedList<float, T> frames, float sceneTime)
        {
            IList<float> times = frames.Keys;
            int count = times.Count;

            for (int i = last; i <= last + 1 && i <= count; i++)
            {
                bool nextIsLater = i == count || times[i] > sceneTime;
                bool previousIsNot = i == 0 || !(times[i - 1] > sceneTime);

                if (nextIsLater && previousIsNot)
                {
                    last = i;
                    return i;
                }
            }

            int low = 0;
            int high = count;

            while (low < high)
            {
                int middle = (low + high) / 2;

                if (times[middle] > sceneTime)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            last = low;
            return low;
        }
    }
}
