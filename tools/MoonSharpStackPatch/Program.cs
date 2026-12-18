using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MethodAttributes = Mono.Cecil.MethodAttributes;
using FieldAttributes = Mono.Cecil.FieldAttributes;

const string StackName = "MoonSharp.Interpreter.DataStructs.FastStack`1";
const string OriginalSha256 = "d1caf8c1a1cd7669b749d4cacdda88e949d5138b86e8ac3f73943abebd6e7e18";
string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
if (args.Length != 2) throw new ArgumentException("Usage: MoonSharpStackPatch ORIGINAL.dll NEW.dll");
string original = Path.GetFullPath(args[0]), destination = Path.GetFullPath(args[1]);
if (Hash(original) != OriginalSha256) throw new InvalidOperationException("Only the pinned MoonSharp 2.0.0 netstandard1.6 input is supported");
if (File.Exists(destination)) throw new IOException("Output must be new");
using var assembly = AssemblyDefinition.ReadAssembly(original);
if (assembly.Name.HasPublicKey) throw new InvalidOperationException("Do not modify a signed input");
var module = assembly.MainModule;
var stack = module.GetType(StackName);
var self = new GenericInstanceType(stack);
self.GenericArguments.Add(stack.GenericParameters[0]);
FieldReference Field(FieldDefinition field) => new(field.Name, field.FieldType, self);
var storage = Field(stack.Fields.Single(f => f.Name == "m_Storage"));
var head = Field(stack.Fields.Single(f => f.Name == "m_HeadIdx"));
var maximumField = new FieldDefinition("m_MaxCapacity", FieldAttributes.Private, module.TypeSystem.Int32);
stack.Fields.Add(maximumField);
var maximum = Field(maximumField);
var ensure = new MethodDefinition("EnsureCapacity", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
ensure.ImplAttributes |= Mono.Cecil.MethodImplAttributes.AggressiveInlining;
ensure.Parameters.Add(new ParameterDefinition("required", Mono.Cecil.ParameterAttributes.None, module.TypeSystem.Int32));
stack.Methods.Add(ensure);
var ensureRef = new MethodReference(ensure.Name, module.TypeSystem.Void, self) { HasThis = true };
ensureRef.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
MethodReference MathInt(string name)
{
    var method = new MethodReference(name, module.TypeSystem.Int32,
        new TypeReference("System", "Math", module, module.TypeSystem.CoreLibrary));
    method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
    method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
    return method;
}
var resize = new MethodReference("Resize", module.TypeSystem.Void,
    new TypeReference("System", "Array", module, module.TypeSystem.CoreLibrary));
var element = new GenericParameter("T", resize);
resize.GenericParameters.Add(element);
resize.Parameters.Add(new ParameterDefinition(new ByReferenceType(new ArrayType(element))));
resize.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
var typedResize = new GenericInstanceMethod(resize);
typedResize.GenericArguments.Add(stack.GenericParameters[0]);
var il = ensure.Body.GetILProcessor();
ensure.Body.InitLocals = true;
ensure.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
var done = Instruction.Create(OpCodes.Ret);
void Emit(OpCode code) => il.Append(Instruction.Create(code));
void Capacity() { Emit(OpCodes.Ldarg_0); il.Append(Instruction.Create(OpCodes.Ldfld, storage)); Emit(OpCodes.Ldlen); Emit(OpCodes.Conv_I4); }
Emit(OpCodes.Ldarg_1); Capacity(); il.Append(Instruction.Create(OpCodes.Ble, done));
Emit(OpCodes.Ldarg_0); il.Append(Instruction.Create(OpCodes.Ldfld, maximum));
Emit(OpCodes.Ldarg_1); Capacity(); Emit(OpCodes.Ldc_I4_2); Emit(OpCodes.Mul);
il.Append(Instruction.Create(OpCodes.Call, MathInt("Max")));
il.Append(Instruction.Create(OpCodes.Call, MathInt("Min"))); Emit(OpCodes.Stloc_0);
Emit(OpCodes.Ldloc_0); Capacity(); il.Append(Instruction.Create(OpCodes.Ble, done));
Emit(OpCodes.Ldarg_0); il.Append(Instruction.Create(OpCodes.Ldflda, storage)); Emit(OpCodes.Ldloc_0);
il.Append(Instruction.Create(OpCodes.Call, typedResize)); il.Append(done);

var ctor = stack.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1);
var ctorIl = ctor.Body.GetILProcessor();
var baseCall = ctor.Body.Instructions.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m && m.DeclaringType.FullName == "System.Object" && m.Name == ".ctor");
var cursor = baseCall;
foreach (var instruction in new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Stfld, maximum) })
{ ctorIl.InsertAfter(cursor, instruction); cursor = instruction; }
var newArray = ctor.Body.Instructions.Single(i => i.OpCode == OpCodes.Newarr);
ctorIl.InsertBefore(newArray, Instruction.Create(OpCodes.Ldc_I4, 256));
ctorIl.InsertBefore(newArray, Instruction.Create(OpCodes.Call, MathInt("Min")));

void Guard(MethodDefinition method, params Instruction[] required)
{
    var processor = method.Body.GetILProcessor();
    var first = method.Body.Instructions[0];
    processor.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
    foreach (var instruction in required) processor.InsertBefore(first, instruction);
    processor.InsertBefore(first, Instruction.Create(OpCodes.Call, ensureRef));
}
Instruction Arg(int index) => Instruction.Create(index == 1 ? OpCodes.Ldarg_1 : OpCodes.Ldarg_2);
Instruction Head() => Instruction.Create(OpCodes.Ldfld, head);
foreach (var method in stack.Methods.ToArray())
{
    if (method.Name is "get_Item" or "set_Item" || method.Name == "Zero" && method.Parameters.Count == 1)
        Guard(method, Arg(1), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Add));
    else if (method.Name == "Push")
        Guard(method, Instruction.Create(OpCodes.Ldarg_0), Head(), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Add));
    else if (method.Name == "Expand")
        Guard(method, Instruction.Create(OpCodes.Ldarg_0), Head(), Arg(1), Instruction.Create(OpCodes.Add));
    else if (method.Name is "Peek" or "Set")
        Guard(method, Instruction.Create(OpCodes.Ldarg_0), Head(), Arg(1), Instruction.Create(OpCodes.Sub));
    else if (method.Name == "Zero" && method.Parameters.Count == 2)
        Guard(method, Arg(2), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Add));
    else if (method.Name is "RemoveLast" or "Pop")
        Guard(method, Instruction.Create(OpCodes.Ldarg_0), Head());
}
module.Mvid = new Guid(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("ew4-moonsharp-bounded-stack-v1"))[..16]);
Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
assembly.Write(destination, new WriterParameters { Timestamp = 0 });
using (var baseline = AssemblyDefinition.ReadAssembly(original))
using (var candidate = AssemblyDefinition.ReadAssembly(destination))
{
    if (!baseline.MainModule.AssemblyReferences.Select(r => r.FullName).SequenceEqual(candidate.MainModule.AssemblyReferences.Select(r => r.FullName)))
        throw new InvalidOperationException("Assembly dependencies changed");
    IEnumerable<TypeDefinition> Types(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(Types));
    var types = candidate.MainModule.Types.SelectMany(Types).ToDictionary(t => t.FullName);
    foreach (var method in baseline.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
    {
        if (method.DeclaringType.FullName == StackName || !method.HasBody) continue;
        string Instructions(MethodDefinition owner) => string.Join("\n", owner.Body.Instructions.Select(i =>
            i.OpCode.Name + ":" + (i.Operand switch
            {
                Instruction jump => owner.Body.Instructions.IndexOf(jump).ToString(),
                Instruction[] jumps => string.Join(",", jumps.Select(j => owner.Body.Instructions.IndexOf(j))),
                _ => i.Operand?.ToString()
            })));
        var counterpart = types[method.DeclaringType.FullName].Methods[method.DeclaringType.Methods.IndexOf(method)];
        if (method.FullName != counterpart.FullName || Instructions(method) != Instructions(counterpart))
            throw new InvalidOperationException("Unrelated method changed: " + method.FullName);
    }
}
CheckStacks(original, destination);
Console.WriteLine(JsonSerializer.Serialize(new { errors = 0, originalSha256 = Hash(original), patchedSha256 = Hash(destination), initialCapacity = 256, virtualCapacityUnchanged = true }));

static void CheckStacks(string original, string patched)
{
    var first = new AssemblyLoadContext("stack-original", true);
    var second = new AssemblyLoadContext("stack-patched", true);
    Type Stack(AssemblyLoadContext context, string path) => context.LoadFromAssemblyPath(path)
        .GetType("MoonSharp.Interpreter.DataStructs.FastStack`1", true)!.MakeGenericType(typeof(object));
    Type a = Stack(first, original), b = Stack(second, patched);
    object New(Type type, int capacity) => Activator.CreateInstance(type, [capacity])!;
    object? Call(object target, string name, params object?[] values) => target.GetType().GetMethod(name)!.Invoke(target, values);
    void Same(object x, object y, string name, params object?[] values)
    {
        object? Run(object target) { try { return Call(target, name, values); } catch (TargetInvocationException error) { return error.InnerException!.GetType().FullName; } }
        if (!Equals(Run(x), Run(y))) throw new InvalidOperationException("Stack behavior differs: " + name);
    }
    foreach (int capacity in new[] { 0, 1, 255, 256, 257, 1024, 131072 })
    {
        object x = New(a, capacity), y = New(b, capacity);
        for (int i = 0; i < Math.Min(capacity + 1, 2048); i++) Same(x, y, "Push", "value." + i);
        Same(x, y, "get_Count");
        Same(x, y, "Clear");
        Same(x, y, "Expand", capacity);
        Same(x, y, "get_Item", Math.Max(0, capacity - 1));
        Same(x, y, "set_Item", Math.Max(0, capacity - 1), "last");
        Same(x, y, "Peek", 0);
        Same(x, y, "Set", 0, "last-again");
        Same(x, y, "RemoveLast", Math.Min(capacity, 2));
        Same(x, y, "get_Count");
        Same(x, y, "Clear");
        Same(x, y, "Expand", capacity + 1);
        Same(x, y, "Push", "overflow");
        Same(x, y, "get_Count");
    }
    object growingA = New(a, 131072), growingB = New(b, 131072);
    for (int i = 0; i < 4096; i++) Same(growingA, growingB, "Push", "retained." + i);
    for (int i = 0; i < 4096; i++) Same(growingA, growingB, "Pop");
    foreach (var context in new[] { first, second })
    {
        var lua = context.Assemblies.Single();
        var scriptType = lua.GetType("MoonSharp.Interpreter.Script", true)!;
        var tableType = lua.GetType("MoonSharp.Interpreter.Table", true)!;
        var run = scriptType.GetMethod("DoString", [typeof(string), tableType, typeof(string)])!;
        var script = Activator.CreateInstance(scriptType)!;
        var result = run.Invoke(script, ["local function f(n) if n == 0 then return 1 end local x = f(n-1) return x+1 end return f(600)", null, "stack-growth"])!;
        if ((double)result.GetType().GetProperty("Number")!.GetValue(result)! != 601)
            throw new InvalidOperationException("Lua recursion changed across stack growth");
    }
    first.Unload(); second.Unload();
}
