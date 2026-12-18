using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Keep the existing bounded stack library intact. Add a binary-load entry point
// that lets BinaryReader use MemoryStream's optimized primitive reads.
const string InputHash = "7b3d261e423e0ac00b23c66cef8db1cceba997c16999436b98ebcfbc9e17d2e4";
if (args.Length != 2) throw new ArgumentException("MoonSharpStreamPatch BOUNDED_STACK.dll NEW.dll");
string input = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
if (Hash(input) != InputHash || File.Exists(output)) throw new InvalidOperationException("Pinned input and new output required");
using var assembly = AssemblyDefinition.ReadAssembly(input);
var module = assembly.MainModule;
MethodDefinition CopyMethod(MethodDefinition original, string name)
{
    var method = new MethodDefinition(name, original.Attributes, original.ReturnType) { ImplAttributes = original.ImplAttributes };
    foreach (var p in original.Parameters) method.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
    original.DeclaringType.Methods.Add(method);
    method.Body.InitLocals = original.Body.InitLocals;
    method.Body.MaxStackSize = original.Body.MaxStackSize + 5;
    var variables = original.Body.Variables.ToDictionary(v => v, v => new VariableDefinition(v.VariableType));
    foreach (var v in original.Body.Variables) method.Body.Variables.Add(variables[v]);
    var instructions = original.Body.Instructions.ToDictionary(i => i, _ => Instruction.Create(OpCodes.Nop));
    foreach (var i in original.Body.Instructions)
    {
        var c = instructions[i]; c.OpCode = i.OpCode;
        c.Operand = i.Operand switch {
            Instruction jump => instructions[jump], Instruction[] jumps => jumps.Select(j => instructions[j]).ToArray(),
            VariableDefinition v => variables[v], ParameterDefinition p => method.Parameters[p.Index], _ => i.Operand };
        method.Body.Instructions.Add(c);
    }
    Instruction? Map(Instruction? i) => i == null ? null : instructions[i];
    foreach (var e in original.Body.ExceptionHandlers) method.Body.ExceptionHandlers.Add(new(e.HandlerType) {
        TryStart=Map(e.TryStart), TryEnd=Map(e.TryEnd), HandlerStart=Map(e.HandlerStart), HandlerEnd=Map(e.HandlerEnd),
        FilterStart=Map(e.FilterStart), CatchType=e.CatchType });
    return method;
}
void LeaveOpenConstructor(MethodDefinition method, string typeName)
{
    var instruction = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj
        && i.Operand is MethodReference m && m.DeclaringType.FullName == typeName);
    var previous = (MethodReference)instruction.Operand;
    var constructor = new MethodReference(".ctor", module.TypeSystem.Void, previous.DeclaringType) { HasThis = true };
    foreach (var p in previous.Parameters) constructor.Parameters.Add(new(p.ParameterType));
    constructor.Parameters.Add(new(module.TypeSystem.Boolean));
    method.Body.GetILProcessor().InsertBefore(instruction, Instruction.Create(OpCodes.Ldc_I4_1));
    instruction.Operand = constructor;
}
var reader = module.GetType("MoonSharp.Interpreter.IO.BinDumpBinaryReader");
var oldCtor = reader.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 2);
var newCtor = CopyMethod(oldCtor, ".ctor");
newCtor.Parameters.Add(new("leaveOpen", Mono.Cecil.ParameterAttributes.None, module.TypeSystem.Boolean));
var baseCall = newCtor.Body.Instructions.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m && m.Name == ".ctor");
var oldBase = (MethodReference)baseCall.Operand;
var newBase = new MethodReference(".ctor", module.TypeSystem.Void, oldBase.DeclaringType) { HasThis = true };
foreach (var p in oldBase.Parameters) newBase.Parameters.Add(new(p.ParameterType));
newBase.Parameters.Add(new(module.TypeSystem.Boolean));
newCtor.Body.GetILProcessor().InsertBefore(baseCall, Instruction.Create(OpCodes.Ldarg_3));
baseCall.Operand = newBase;

var processor = module.GetType("MoonSharp.Interpreter.Execution.VM.Processor");
var header = CopyMethod(processor.Methods.Single(m => m.Name == "IsDumpStream"), "IsDumpStreamLeaveOpen");
LeaveOpenConstructor(header, "System.IO.BinaryReader");
var undump = CopyMethod(processor.Methods.Single(m => m.Name == "Undump"), "UndumpLeaveOpen");
var readerNew = undump.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference m
    && m.DeclaringType.FullName == reader.FullName);
undump.Body.GetILProcessor().InsertBefore(readerNew, Instruction.Create(OpCodes.Ldc_I4_1)); readerNew.Operand = newCtor;
var script = module.GetType("MoonSharp.Interpreter.Script");
var load = CopyMethod(script.Methods.Single(m => m.Name == "LoadStream"), "LoadBinaryUnwrapped");
var wrapper = load.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference m
    && m.DeclaringType.FullName == "MoonSharp.Interpreter.IO.UndisposableStream");
wrapper.OpCode = OpCodes.Nop; wrapper.Operand = null;
foreach (var instruction in load.Body.Instructions)
    if (instruction.Operand is MethodReference m && m.DeclaringType.FullName == processor.FullName)
    {
        if (m.Name == "IsDumpStream") instruction.Operand = header;
        if (m.Name == "Undump") instruction.Operand = undump;
    }
// Preserve the original text path's UTF8/BOM handling and leave-open ownership.
var streamReader = load.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference m
    && m.DeclaringType.FullName == "System.IO.StreamReader");
var ctor = (MethodReference)streamReader.Operand;
var encodingGetter = (MethodReference)header.Body.Instructions.First(i => i.Operand is MethodReference m
    && m.Name == "get_UTF8").Operand;
var textCtor = new MethodReference(".ctor", module.TypeSystem.Void, ctor.DeclaringType) { HasThis = true };
textCtor.Parameters.Add(new(ctor.Parameters[0].ParameterType));
textCtor.Parameters.Add(new(encodingGetter.ReturnType));
textCtor.Parameters.Add(new(module.TypeSystem.Boolean)); textCtor.Parameters.Add(new(module.TypeSystem.Int32));
textCtor.Parameters.Add(new(module.TypeSystem.Boolean));
var loadIl = load.Body.GetILProcessor();
foreach (var instruction in new[] { Instruction.Create(OpCodes.Call, encodingGetter), Instruction.Create(OpCodes.Ldc_I4_1),
    Instruction.Create(OpCodes.Ldc_I4, 1024), Instruction.Create(OpCodes.Ldc_I4_1) }) loadIl.InsertBefore(streamReader, instruction);
streamReader.Operand = textCtor;
module.Mvid = new Guid(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("ew4-moonsharp-direct-binary-v1"))[..16]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
assembly.Write(output, new WriterParameters { Timestamp = 0 });
using (var result = AssemblyDefinition.ReadAssembly(output))
{
    if (!module.AssemblyReferences.Select(r => r.FullName).SequenceEqual(result.MainModule.AssemblyReferences.Select(r => r.FullName)))
        throw new InvalidOperationException("Assembly references changed");
    using var baseline = AssemblyDefinition.ReadAssembly(input);
    string Body(MethodDefinition m) => !m.HasBody ? "" : string.Join("\n", m.Body.Instructions.Select(i => i.OpCode + ":" + (i.Operand switch {
        Instruction j => m.Body.Instructions.IndexOf(j).ToString(), Instruction[] js => string.Join(",",js.Select(j=>m.Body.Instructions.IndexOf(j))),
        _ => i.Operand?.ToString() })));
    IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));
    foreach (var type in baseline.MainModule.Types.SelectMany(AllTypes))
        foreach (var method in type.Methods)
        {
            var candidate = result.MainModule.GetType(type.FullName).Methods[type.Methods.IndexOf(method)];
            if (candidate.FullName != method.FullName) throw new InvalidOperationException("Method order changed: " + method.FullName);
            if (Body(method) != Body(candidate)) throw new InvalidOperationException("Existing method changed: " + method.FullName);
        }
}
var context = new AssemblyLoadContext("direct-stream-check", true);
var dll = context.LoadFromAssemblyPath(output);
var scriptType = dll.GetType("MoonSharp.Interpreter.Script", true)!;
var tableType = dll.GetType("MoonSharp.Interpreter.Table", true)!;
var dynType = dll.GetType("MoonSharp.Interpreter.DynValue", true)!;
object New() => Activator.CreateInstance(scriptType)!;
var loadSource = scriptType.GetMethod("LoadString", [typeof(string), tableType, typeof(string)])!;
var dump = scriptType.GetMethod("Dump", [dynType, typeof(Stream)])!;
var regular = scriptType.GetMethod("LoadStream", [typeof(Stream), tableType, typeof(string)])!;
var direct = scriptType.GetMethod("LoadBinaryUnwrapped", [typeof(Stream), tableType, typeof(string)])!;
var call = scriptType.GetMethod("Call", [dynType, typeof(object[])])!;
byte[] Compile(string source)
{
    var compiler = New(); var entry = loadSource.Invoke(compiler, [source, null, "stream-test"])!;
    using var bytes = new MemoryStream(); dump.Invoke(compiler, [entry, bytes]); return bytes.ToArray();
}
double Number(object dyn) => (double)dynType.GetProperty("Number")!.GetValue(dyn)!;
int checks = 0;
foreach (string source in new[] { "return 42", "return 1.23456789012345", "local a={};for i=1,400 do a[i]=i end return a[400]",
    "local x=1; local function f() x=x+1 return x end return f()+f()", "return ('你好'):len()", "return 1/0" })
{
    byte[] bytes=Compile(source);
    double[] answers = new double[2];
    for (int side=0;side<2;side++)
    {
        var vm=New(); using var stream=new MemoryStream(bytes);
        var entry=(side==0?regular:direct).Invoke(vm,[stream,null,"stream-test"])!;
        if(!stream.CanRead)throw new InvalidOperationException("Caller stream closed"); checks++;
        answers[side]=Number(call.Invoke(vm,[entry,Array.Empty<object>()])!);
    }
    if(!answers[0].Equals(answers[1]))throw new InvalidOperationException("Script result changed"); checks++;
}
object? Error(MethodInfo method, byte[] bytes)
{
    using var stream=new MemoryStream(bytes);
    try { method.Invoke(New(),[stream,null,"invalid-input"]); return null; }
    catch(TargetInvocationException e) { if(!stream.CanRead)throw new InvalidOperationException("Invalid input closed caller stream");
        return e.InnerException!.GetType().FullName; }
}
var sampleChunk=Compile("return 4.25");
foreach (int length in new[]{0,1,7,8,9,12,sampleChunk.Length-1})
{
    byte[] bytes=sampleChunk[..length];
    if(!Equals(Error(regular,bytes),Error(direct,bytes)))throw new InvalidOperationException("Malformed input result changed");checks++;
}
var badVersion=(byte[])sampleChunk.Clone();badVersion[8]^=0x40;
if(!Equals(Error(regular,badVersion),Error(direct,badVersion)))throw new InvalidOperationException("Version check changed");checks++;
foreach(var method in new[]{regular,direct})
{
    var vm=New();using var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("return 7.5"));
    var entry=method.Invoke(vm,[stream,null,"text"]);
    if(!stream.CanRead || Number(call.Invoke(vm,[entry,Array.Empty<object>()])!)!=7.5)throw new InvalidOperationException("Text fallback changed");checks++;
}
var large = Compile("local t={" + string.Join(",", Enumerable.Range(1,8000).Select(i=>i+".125")) + "};return t[8000]");
var timings=new List<object>();
for(int repeat=0;repeat<8;repeat++)
    foreach(var method in repeat%2==0?new[]{regular,direct}:new[]{direct,regular})
    {
        var vm=New();using var stream=new MemoryStream(large);var clock=Stopwatch.StartNew();
        var entry=method.Invoke(vm,[stream,null,"timing"]);clock.Stop();
        timings.Add(new{method=method.Name,ms=clock.Elapsed.TotalMilliseconds});
    }
context.Unload();
Console.WriteLine(JsonSerializer.Serialize(new{errors=0,checks,inputSha256=InputHash,outputSha256=Hash(output),
    existingMethodsUnchanged=true,assemblyReferencesUnchanged=true,timings}));
