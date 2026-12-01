using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>图表画布尺寸：结果区宽度不固定，SVG 用 viewBox 缩放，给一个宽高即可。</summary>
    /// <summary>
    /// 图表交互桥：把点击/滚轮换算成画布坐标，回传给宿主；宿主算完状态再回写这一块的 SVG。
    /// </summary>
    /// <remarks>
    /// 为什么要脚本：WPF 端的结果是 WebView 里的静态 HTML，SVG 本身不会发事件。
    /// 这段脚本只做<b>搬运</b>，判定（点没点中图例、放大几倍）全部在内核
    /// <see cref="ChartInteraction"/> —— 与 Avalonia 自绘走同一套，两端不会出现「一边点得中一边点不中」。
    /// <para>
    /// 坐标必须先按 <c>data-w/data-h</c> 还原：SVG 用 <c>max-width:100%</c> 缩放，
    /// 直接拿 clientX 当画布坐标的话，窗口一宽图例就点偏了。
    /// </para>
    /// </remarks>
    private const string ChartInteractionScript = """
        <script>
        (() => {
          const api = window.chrome && window.chrome.webview;
          if (!api) return;
          const host = target => (target && target.closest) ? target.closest('.lp-chart') : null;
          const idOf = el => parseInt(el.dataset.chart || '-1', 10);
          const point = (el, ev) => {
            const svg = el.querySelector('svg') || el;
            const rect = svg.getBoundingClientRect();
            const w = parseFloat(el.dataset.w || '720');
            const h = parseFloat(el.dataset.h || '280');
            return {
              x: rect.width > 0 ? (ev.clientX - rect.left) * (w / rect.width) : 0,
              y: rect.height > 0 ? (ev.clientY - rect.top) * (h / rect.height) : 0
            };
          };
          document.addEventListener('click', ev => {
            const el = host(ev.target);
            // detail > 1 是双击产生的第二次按下，交给 dblclick 复位，否则会「切一下再复位」闪两下。
            if (!el || ev.detail !== 1) return;
            const p = point(el, ev);
            api.postMessage({
              kind: 'chart', id: idOf(el), action: 'toggle', x: p.x, y: p.y,
              ctrl: ev.ctrlKey
            });
          }, true);
          document.addEventListener('dblclick', ev => {
            const el = host(ev.target);
            if (!el) return;
            api.postMessage({ kind: 'chart', id: idOf(el), action: 'reset' });
          }, true);
          document.addEventListener('wheel', ev => {
            const el = host(ev.target);
            if (!el) return;
            const p = point(el, ev);
            api.postMessage({
              kind: 'chart', id: idOf(el), action: 'zoom', x: p.x, y: p.y,
              delta: ev.deltaY < 0 ? 1 : -1
            });
            ev.preventDefault();
          }, { capture: true, passive: false });
          window.lpApplyChart = (id, markup) => {
            const el = document.querySelector('.lp-chart[data-chart="' + id + '"]');
            if (el) el.innerHTML = markup;
          };
        })();
        </script>
        """;

    /// <summary>
    /// 收到图表交互消息：点图例、滚轮缩放、双击复位。
    /// </summary>
    /// <remarks>
    /// 只是把「事件 → 新状态」这一步交给内核，再把新 SVG 写回那一块 div。
    /// 不做整页重导航：重导航会丢滚动位置，用户点一下图例结果跳回顶部，比不做交互更烦人。
    /// </remarks>
    private async void OnWebViewMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            // 结果页上同时跑着两套交互（图表 / 控件），靠消息里的 kind 分流。
            if (ControlEvent.TryParse(e.WebMessageAsJson) is { } controlEvent)
            {
                await DispatchControlEventAsync(controlEvent).ConfigureAwait(true);
                return;
            }

            var outcome = HandleChartMessage(e.WebMessageAsJson, ChartsInResults(), _chartStates, ThemeManager.IsDark);
            if (outcome is null)
            {
                return;
            }

            // 下钻不改视图：本页既不换 SVG 也不重画（顺手重渲染会让滚动位置抖一下）。
            if (outcome.DrillDown is { } request)
            {
                ChartDrillDownRequested?.Invoke(this, request);
                return;
            }

            if (outcome.SvgMarkup is not { } svg)
            {
                return;
            }

            var script = $"window.lpApplyChart({outcome.Id}, {JsonSerializer.Serialize(svg)});";
            await WebView.CoreWebView2!.ExecuteScriptAsync(script).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // 交互消息坏掉不该打断结果展示：静默失败，与「点了一下但没命中」表现一致。
            Debug.WriteLine($"图表交互消息处理失败：{ex}");
        }
        catch (Exception ex)
        {
            // WebView 正在导航时 ExecuteScriptAsync 会抛，属正常竞争，不当错误上报。
            Debug.WriteLine($"图表交互回写失败：{ex}");
        }
    }

    /// <summary>
    /// 处理一条来自 WebView 的图表交互消息：命中判定 → 推进状态 → 按新状态重渲染。
    /// </summary>
    /// <remarks>
    /// 【为什么单独拆出来】这一段是 WPF 端图表的全部逻辑，但它原本埋在一个 <c>async void</c>
    /// 事件处理里，除了「开个 WebView 用鼠标点」没有任何办法验证 —— 而 WebView2 在单测里起不来。
    /// 拆成纯函数后，喂一条 JSON 就能读回 <see cref="ChartMessageOutcome.State"/>，
    /// 与 Arc 的 <c>--shot</c> 读回 <c>hidden/zoom</c> 是同一个判据：<b>不靠像素猜</b>。
    /// <para>
    /// 壳层只剩「把坐标搬进来、把 SVG 搬回去」两件事。
    /// </para>
    /// </remarks>
    /// <returns>null 表示「没命中或消息无效，什么都不做」。</returns>
    internal static ChartMessageOutcome? HandleChartMessage(
        string json,
        IReadOnlyList<ChartSpec?> specs,
        IList<ChartViewState> chartStates,
        bool dark)
    {
        using var document = TryParseJson(json);
        if (document is null)
        {
            return null;
        }

        var root = document.RootElement;
        if (!root.TryGetProperty("kind", out var kind)
            || kind.ValueKind != JsonValueKind.String
            || kind.GetString() != "chart"
            || !root.TryGetProperty("id", out var idElement)
            || !idElement.TryGetInt32(out var id)
            || id < 0
            || id >= chartStates.Count
            || id >= specs.Count)
        {
            return null;
        }

        var spec = specs[id];
        var state = chartStates[id];
        var layout = ChartGeometry.Compute(spec, ChartWidth, ChartHeight, state);

        switch (root.TryGetProperty("action", out var action) ? action.GetString() : null)
        {
            case "toggle":
            {
                if (!TryGetPoint(root, out var x, out var y))
                {
                    return null;
                }

                // 图例优先：被隐藏的系列仍留在图例里，若先判数据点，点回来会变成下钻。
                if (ChartInteraction.HitLegend(layout, x, y) is { } item)
                {
                    state = ChartInteraction.ToggleLegend(state, item);
                    break;
                }

                // 图例之外再试数据点：命中就交给宿主插到编辑器。
                if (ChartDrillDown.HitPoint(layout, x, y) is not { } marker)
                {
                    return null;
                }

                return new ChartMessageOutcome(
                    id,
                    state,
                    null,
                    new ChartDrillDownRequest(marker, IsValueInsert(root) ? ChartInsertKind.Value : ChartInsertKind.Label));
            }

            case "zoom":
            {
                if (!TryGetPoint(root, out _, out var y)
                    || !root.TryGetProperty("delta", out var deltaElement)
                    || !deltaElement.TryGetDouble(out var delta))
                {
                    return null;
                }

                state = ChartInteraction.Zoom(
                    state, ChartInteraction.FactorFor(delta), ChartInteraction.AnchorAt(layout, y));
                break;
            }

            case "reset":
                state = ChartInteraction.Reset();
                break;

            default:
                return null;
        }

        chartStates[id] = state;

        var svg = ChartSvg.Render(
            spec,
            ChartWidth,
            ChartHeight,
            ChartPalette.For(dark),
            dark ? "#D4D4D4" : "#1F1F1F",
            dark ? "#1E1E1E" : "#FFFFFF",
            state);

        return new ChartMessageOutcome(id, state, svg, null);
    }

    private static JsonDocument? TryParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            // 消息坏掉与「点了一下没命中」表现一致：静默忽略。
            return null;
        }
    }

    private static bool TryGetPoint(JsonElement root, out double x, out double y)
    {
        x = 0;
        y = 0;
        return root.TryGetProperty("x", out var xElement)
            && xElement.TryGetDouble(out x)
            && root.TryGetProperty("y", out var yElement)
            && yElement.TryGetDouble(out y);
    }

    /// <summary>这条点击消息带的是「按住了 Ctrl」——带数值而不是分类。</summary>
    private static bool IsValueInsert(JsonElement root) =>
        root.TryGetProperty("ctrl", out var ctrl) && ctrl.ValueKind == JsonValueKind.True;

}
