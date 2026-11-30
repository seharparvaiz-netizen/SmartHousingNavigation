using System;
using System.Collections.Generic;

namespace SmartHousing.BusinessLogic.Structures
{
    public class MinPriorityQueue<T>
    {
        private readonly List<(T Item, double Priority)> _heap = new List<(T, double)>();
        public int Count => _heap.Count;

        public void Enqueue(T item, double priority)
        {
            _heap.Add((item, priority));
            int ci = _heap.Count - 1;
            while (ci > 0)
            {
                int pi = (ci - 1) / 2;
                if (_heap[ci].Priority >= _heap[pi].Priority) break;
                var tmp = _heap[ci]; _heap[ci] = _heap[pi]; _heap[pi] = tmp;
                ci = pi;
            }
        }

        public T Dequeue()
        {
            if (_heap.Count == 0) throw new InvalidOperationException("Queue is empty.");
            T frontItem = _heap[0].Item;
            int li = _heap.Count - 1;
            _heap[0] = _heap[li];
            _heap.RemoveAt(li);

            --li;
            int pi = 0;
            while (true)
            {
                int ci = pi * 2 + 1;
                if (ci > li) break;
                int rc = ci + 1;
                if (rc <= li && _heap[rc].Priority < _heap[ci].Priority) ci = rc;
                if (_heap[pi].Priority <= _heap[ci].Priority) break;
                var tmp = _heap[pi]; _heap[pi] = _heap[ci]; _heap[ci] = tmp;
                pi = ci;
            }
            return frontItem;
        }
    }
}