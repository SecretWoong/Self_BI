using SciChart.Charting.Visuals.Axes.LabelProviders;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SelfBI.Controls.Charts
{
    /// <summary>
    /// X축 라벨을 계층형(Multi-Level)으로 표시하는 제공자입니다.
    /// 예: Child \n Parent 구조를 분석하여 그룹핑 라벨을 생성합니다.
    /// </summary>
    public class StringLabelProvider : NumericLabelProvider
    {
        private readonly List<string> _displayLabels;

        // 생성자: 원본 라벨 리스트("Child\nParent" 형태)를 받아서 처리
        public StringLabelProvider(List<string> labels)
        {
            _displayLabels = ProcessLabels(labels);
        }

        public override string FormatLabel(IComparable dataValue)
        {
            try
            {
                double val = Convert.ToDouble(dataValue);
                // 정수 인덱스일 때만 라벨 표시
                if (Math.Abs(val - Math.Round(val)) > 0.001)
                {
                    return string.Empty;
                }

                int index = (int)Math.Round(val);
                if (index >= 0 && index < _displayLabels.Count)
                {
                    return _displayLabels[index];
                }
            }
            catch { }
            return base.FormatLabel(dataValue);
        }

        // ★ [핵심] 계층형 라벨 그룹핑 처리 로직 (Spotfire 스타일)
        private List<string> ProcessLabels(List<string> original)
        {
            if (original == null || original.Count == 0)
                return new List<string>();

            // 1. 모든 라벨을 줄바꿈 문자(\n) 기준으로 분리하여 2차원 배열처럼 만듦
            var splitLabels = original.Select(l => l.Split('\n')).ToList();
            int depth = splitLabels.Max(l => l.Length); // 최대 깊이 (예: 월/분기/년 = 3)

            var resultMatrix = new string[original.Count][];

            // 초기화: 첫 번째 줄(가장 하위 데이터, Child)은 그대로 복사
            for (int i = 0; i < original.Count; i++)
            {
                resultMatrix[i] = new string[splitLabels[i].Length];
                if (splitLabels[i].Length > 0)
                    resultMatrix[i][0] = splitLabels[i][0];
            }

            // 2. 깊이(Level) 1부터 위로 올라가면서 그룹핑 처리 (Parent 레벨들)
            for (int level = 1; level < depth; level++)
            {
                int start = 0;
                while (start < original.Count)
                {
                    // 현재 레벨의 값이 없으면 건너뜀
                    if (level >= splitLabels[start].Length)
                    {
                        start++;
                        continue;
                    }

                    string currentVal = splitLabels[start][level];
                    int end = start;

                    // 연속된 동일한 값 찾기 (그룹 범위 탐색)
                    while (end + 1 < original.Count &&
                           level < splitLabels[end + 1].Length &&
                           splitLabels[end + 1][level] == currentVal)
                    {
                        end++;
                    }

                    // 3. 그룹핑 시각화 문자 적용
                    int center = start + (end - start) / 2;
                    for (int k = start; k <= end; k++)
                    {
                        if (start == end)
                        {
                            // 그룹이 1개짜리면 그냥 값 표시
                            resultMatrix[k][level] = currentVal;
                        }
                        else if (k == center)
                        {
                            // 중앙에는 값 표시
                            resultMatrix[k][level] = currentVal;
                        }
                        else if (k == start)
                        {
                            // 그룹 시작 부분: └
                            resultMatrix[k][level] = "\u2514";
                        }
                        else if (k == end)
                        {
                            // 그룹 끝 부분: ┘
                            resultMatrix[k][level] = "\u2518";
                        }
                        else
                        {
                            // ★ [변경] 중간 부분을 공백 대신 '─' (가로선)으로 채움
                            // 이렇게 하면 └──── 2024 ────┘ 형태로 연결되어 보임
                            //resultMatrix[k][level] = "\u2500";
                            resultMatrix[k][level] = "";
                        }
                    }
                    start = end + 1;
                }
            }

            // 4. 다시 문자열로 결합 (화면에 표시될 최종 라벨)
            return resultMatrix.Select(arr => string.Join("\n", arr.Where(s => s != null))).ToList();
        }
    }
}
