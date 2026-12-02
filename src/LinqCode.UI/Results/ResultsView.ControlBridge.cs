using System.Diagnostics;
using LinqCode.Abstractions.Results;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>
    /// 控件事件桥：把结果区里的点击 / 输入 / 勾选换算成一条 <c>postMessage</c>，交给宿主转发给脚本。
    /// </summary>
    /// <remarks>
    /// 【只搬运，不判定】与图表交互同一套路：这里不做「这个事件该不该触发」「值变成了什么」的判断，
    /// 全部交给脚本侧的 <c>ScriptDispatcher</c>。判定放在两端任何一侧，
    /// 都会在另一个前端（Avalonia 自绘）上重新实现一遍，然后慢慢分叉。
    /// <para>
    /// 【为什么用事件委托而不是给每个控件挂监听】结果区每次流式输出都会整页重建，
    /// 逐个 <c>addEventListener</c> 得在重建后重新挂一遍；委托挂在 <c>document</c> 上一次就够。
    /// </para>
    /// <para>
    /// 【click 与 change 的重复】<c>&lt;input type=checkbox&gt;</c> 被点会先出 <c>click</c> 再出 <c>change</c>，
    /// 两条都发就是「勾一次、回调跑两次」。所以 <c>click</c> 只处理非表单元素，
    /// 表单元素一律等 <c>change</c> / <c>input</c>。
    /// </para>
    /// </remarks>
    private const string ControlBridgeScript = """
        <script>
        (() => {
          const api = window.chrome && window.chrome.webview;
          if (!api) return;
          const host = el => (el && el.closest) ? el.closest('[data-lp-ctl]') : null;
          const idOf = el => { const h = host(el); return h ? h.dataset.lpCtl : null; };
          const field = el => {
            const h = host(el);
            if (!h) return null;
            if (h.matches('input,select,textarea')) return h;
            return h.querySelector('input,select,textarea') || h;
          };
          const formTags = ['INPUT', 'SELECT', 'TEXTAREA'];

          document.addEventListener('click', ev => {
            const h = host(ev.target);
            if (!h) return;
            const f = field(ev.target);
            if (f && formTags.includes(f.tagName)) return;
            api.postMessage({ kind: 'control', id: h.dataset.lpCtl, ev: 'click' });
          }, true);

          document.addEventListener('input', ev => {
            const f = field(ev.target);
            if (!f) return;
            const id = idOf(ev.target);
            if (!id) return;
            if (f.tagName === 'TEXTAREA') {
              api.postMessage({ kind: 'control', id, ev: 'textInput', text: f.value });
            } else if (f.type === 'text' || f.type === 'password' || f.type === 'search') {
              api.postMessage({ kind: 'control', id, ev: 'textInput', text: f.value });
            } else if (f.type === 'range') {
              api.postMessage({ kind: 'control', id, ev: 'range', num: parseInt(f.value || '0', 10) });
            }
          }, true);

          document.addEventListener('change', ev => {
            const f = field(ev.target);
            if (!f) return;
            const id = idOf(ev.target);
            if (!id) return;
            if (f.type === 'checkbox' || f.type === 'radio') {
              api.postMessage({ kind: 'control', id, ev: 'checked', checked: !!f.checked });
            } else if (f.tagName === 'SELECT') {
              const sel = [];
              for (const option of f.options) if (option.selected) sel.push(option.index);
              api.postMessage({ kind: 'control', id, ev: 'selection', sel });
            } else if (f.type === 'file') {
              const file = f.files && f.files[0];
              api.postMessage({ kind: 'control', id, ev: 'file', text: file ? file.name : '' });
            }
          }, true);

          document.addEventListener('keydown', ev => {
            if (ev.key !== 'Enter') return;
            const f = field(ev.target);
            if (!f || f.tagName !== 'INPUT') return;
            if (f.type !== 'text' && f.type !== 'password') return;
            const id = idOf(ev.target);
            if (!id) return;
            api.postMessage({ kind: 'control', id, ev: 'submit', text: f.value });
          }, true);

          // 已公告过的控件 id：增量追加会再调一次 announce，重复公告会让脚本把用户的输入重置回初值。
          const announced = new Set();
          const announce = () => {
            for (const el of document.querySelectorAll('[data-lp-ctl]')) {
              const id = el.dataset.lpCtl;
              if (announced.has(id)) continue;
              announced.add(id);
              api.postMessage({ kind: 'control', id, ev: 'ready' });
            }
          };
          if (document.readyState === 'loading') {
            document.addEventListener('DOMContentLoaded', announce);
          } else {
            announce();
          }
          // 流式追加的入口：新块直接插到结果容器末尾，不重新导航（滚动位置与展开的图表都保留）。
          window.lpAppendResults = html => {
            const root = document.querySelector('.linqcode-results');
            if (!root) return false;
            root.insertAdjacentHTML('beforeend', html);
            return true;
          };
          window.lpAnnounceControls = announce;

          window.lpMarkDead = id => {
            const el = document.getElementById(id);
            if (el) el.classList.add('lp-dead');
          };
        })();
        </script>
        """;

    /// <summary>把一条控件事件转发给正在运行的查询；没人认领就把控件标灰。</summary>
    /// <remarks>
    /// 「没人认领」有三种情况：查询已经结束（会话已注销）、脚本没 Dump 过这个控件、
    /// 或者事件窗口正好落在两次运行之间。三种情况对用户是同一件事：
    /// <b>这个控件现在点不出任何结果</b>，所以统一标灰，而不是让它看起来还能用。
    /// </remarks>
    private async Task DispatchControlEventAsync(ControlEvent controlEvent)
    {
        var dispatch = _viewModel?.ControlInput;
        if (dispatch is null)
        {
            await MarkControlDeadAsync(controlEvent.ControlId).ConfigureAwait(true);
            return;
        }

        bool handled;
        try
        {
            handled = await dispatch(controlEvent).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 会话正在收尾时发事件会抛（管道已断 / 宿主退出），与「没认领」同义。
            Debug.WriteLine($"控件事件转发失败：{ex}");
            handled = false;
        }

        if (!handled)
        {
            await MarkControlDeadAsync(controlEvent.ControlId).ConfigureAwait(true);
        }
    }

    /// <summary>没有脚本接管时把控件标灰：点了没反应比标灰更让人困惑。</summary>
    private async Task MarkControlDeadAsync(string controlId)
    {
        if (WebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            // id 来自页面上真实的属性值，但仍走一次 JSON 序列化：拼字符串拼错了就是一个注入点。
            var script = $"window.lpMarkDead && window.lpMarkDead({System.Text.Json.JsonSerializer.Serialize(controlId)});";
            await WebView.CoreWebView2.ExecuteScriptAsync(script).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // 导航中执行脚本会抛，属正常竞争。
            Debug.WriteLine($"控件标灰失败：{ex}");
        }
    }
}
