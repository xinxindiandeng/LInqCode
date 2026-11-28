using LinqCode.Core.Results;

namespace LinqCode.Extensibility;

/// <summary>结果渲染插件：只处理自己能识别的对象图。</summary>
public interface IResultRenderer
{
    string Id { get; }

    bool CanRender(ObjectNode node);

    /// <summary>返回 HTML 片段；禁止返回脚本，宿主会清洗。</summary>
    string Render(ObjectNode node);
}
