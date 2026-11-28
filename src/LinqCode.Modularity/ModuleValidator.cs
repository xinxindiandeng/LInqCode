using System.Text.RegularExpressions;
using LinqCode.Abstractions.Modules;

namespace LinqCode.Modularity;

internal static class ModuleValidator
{
    private static readonly Regex IdPattern = new(
        @"^[a-z0-9]+([.\-][a-z0-9]+)+$",
        RegexOptions.CultureInvariant);

    public static void Validate(ModuleDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.Id.Length > 100 || !IdPattern.IsMatch(descriptor.Id))
        {
            throw Invalid($"模块 id 必须是反向域名且不超过 100 字符：{descriptor.Id}");
        }

        if (string.IsNullOrWhiteSpace(descriptor.Name) || descriptor.Name.Length > 100)
        {
            throw Invalid($"模块 {descriptor.Id} 的 name 不能为空且不超过 100 字符");
        }

        if (string.IsNullOrWhiteSpace(descriptor.Version))
        {
            throw Invalid($"模块 {descriptor.Id} 缺少 version");
        }

        if (!Version.TryParse(descriptor.ApiVersion, out _))
        {
            throw Invalid($"模块 {descriptor.Id} 的 apiVersion 非法：{descriptor.ApiVersion}");
        }

        foreach (var activation in descriptor.Activation)
        {
            var requiresTarget = activation.Kind is not (ActivationKind.Startup or ActivationKind.OnDemand);
            if (requiresTarget && string.IsNullOrWhiteSpace(activation.Target))
            {
                throw Invalid($"模块 {descriptor.Id} 的激活事件 {activation.Kind} 缺少目标");
            }

            if (!requiresTarget && activation.Target is not null)
            {
                throw Invalid($"模块 {descriptor.Id} 的激活事件 {activation.Kind} 不能带目标");
            }
        }

        foreach (var contribution in descriptor.Contributions)
        {
            if (string.IsNullOrWhiteSpace(contribution.Point) || string.IsNullOrWhiteSpace(contribution.Id))
            {
                throw Invalid($"模块 {descriptor.Id} 的贡献项缺少 point 或 id");
            }
        }

        foreach (var dependency in descriptor.Dependencies)
        {
            if (string.IsNullOrWhiteSpace(dependency.Id))
            {
                throw Invalid($"模块 {descriptor.Id} 的依赖缺少 id");
            }

            if (string.Equals(dependency.Id, descriptor.Id, StringComparison.Ordinal))
            {
                throw Invalid($"模块 {descriptor.Id} 不能依赖自身");
            }
        }
    }

    private static ModuleException Invalid(string message) =>
        new(ModuleErrorCodes.InvalidDescriptor, message);
}
