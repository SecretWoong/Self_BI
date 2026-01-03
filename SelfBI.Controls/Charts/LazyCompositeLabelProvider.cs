using SciChart.Charting.Visuals.Axes.LabelProviders;
using System;
using System.Collections.Generic;

namespace SelfBI.Controls.Charts
{
    /// <summary>
    /// X축 인덱스(0..N-1)에 대해, 필요할 때만 라벨 문자열을 생성하는 Lazy LabelProvider
    /// - 대량 데이터에서 List<string> 라벨 전체 생성/보관을 제거
    /// - 내부 캐시는 제한 크기로 유지
    /// </summary>
    public class LazyCompositeLabelProvider : NumericLabelProvider
    {
        private readonly Func<int, string> _labelFactory;
        private readonly Dictionary<int, string> _cache = new Dictionary<int, string>();
        private readonly Queue<int> _fifo = new Queue<int>();

        public int MaxCacheSize
        {
            get;
        }

        public LazyCompositeLabelProvider(Func<int, string> labelFactory, int maxCacheSize = 2000)
        {
            _labelFactory = labelFactory ?? throw new ArgumentNullException(nameof(labelFactory));
            MaxCacheSize = Math.Max(0, maxCacheSize);
        }

        public override string FormatLabel(IComparable dataValue)
        {
            try
            {
                double v = Convert.ToDouble(dataValue);
                // 축 눈금이 소수로 들어오면 라벨 비움
                if (Math.Abs(v - Math.Round(v)) > 0.001)
                {
                    return string.Empty;
                }

                int index = (int)Math.Round(v);
                return GetOrCreate(index);
            }
            catch
            {
                return base.FormatLabel(dataValue);
            }
        }

        private string GetOrCreate(int index)
        {
            if (index < 0)
            {
                return string.Empty;
            }

            if (_cache.TryGetValue(index, out string s))
            {
                return s;
            }

            s = _labelFactory(index) ?? string.Empty;

            if (MaxCacheSize > 0)
            {
                _cache[index] = s;
                _fifo.Enqueue(index);

                while (_cache.Count > MaxCacheSize && _fifo.Count > 0)
                {
                    int old = _fifo.Dequeue();
                    _cache.Remove(old);
                }
            }

            return s;
        }


        public void ClearCache()
        {
            _cache.Clear();
            _fifo.Clear();
        }
    }
}
