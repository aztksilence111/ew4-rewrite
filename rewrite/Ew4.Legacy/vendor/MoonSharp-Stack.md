# MoonSharp 2.0.0 有界按需栈

沿用MoonSharp 2.0.0的程序集身份及公开接口。仅内部FastStack改为256槽起步、
按需倍增，保留构造容量131072的逻辑边界；每个VM和协程仍有独立的私有栈。
模块、指令、沙箱预算、全局表隔离和随机数接口不变。

原始netstandard1.6 DLL SHA256：
d1caf8c1a1cd7669b749d4cacdda88e949d5138b86e8ac3f73943abebd6e7e18。
补丁DLL SHA256：
7b3d261e423e0ac00b23c66cef8db1cceba997c16999436b98ebcfbc9e17d2e4。

生成源码与校验见项目tools/MoonSharpStackPatch/；补丁通过Mono.Cecil在构建前生成，
运行时不携带补丁工具或Cecil，也不使用反射调整栈。输入摘要严格固定，其他MoonSharp
版本必须重新审查，禁止仅改摘要放行。生成器验证未修改的解释器方法和依赖。

[上游MIT许可证](../../mod-kit/licenses/MoonSharp-LICENSE.txt)。
