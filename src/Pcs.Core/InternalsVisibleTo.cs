using System.Runtime.CompilerServices;

// 测试程序集需要访问 internal 的会话接口与测试钩子；仅对测试开放，不影响宿主边界。
[assembly: InternalsVisibleTo("AiTests")]
[assembly: InternalsVisibleTo("VisionTests")]
[assembly: InternalsVisibleTo("MethodTests")]
[assembly: InternalsVisibleTo("StoreTests")]
[assembly: InternalsVisibleTo("RunnerTests")]
[assembly: InternalsVisibleTo("UiTests")]
[assembly: InternalsVisibleTo("DialogRevisionTests")]
[assembly: InternalsVisibleTo("BrowserTests")]
[assembly: InternalsVisibleTo("CdpFlowTests")]