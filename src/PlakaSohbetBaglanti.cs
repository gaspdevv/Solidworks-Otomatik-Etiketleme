using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

var original = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
var helper = Path.GetFullPath(args[2]);
var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(original)));
var supported = new HashSet<string> {
    "62A34AF1FAECE945C260B7E80AEF4FA7E03E7C7A6DFC532D22FF8B0FC9DD1877",
    "47CCD8F686D9941EDEE72EA73AF034F63736D760F3AA7AD23465FA5FDB61B2FC"
};
if (!supported.Contains(digest) || original == output)
    throw new InvalidOperationException("Beklenen kaynak Co-Pilot paketi bulunamadı.");
using var assembly = AssemblyDefinition.ReadAssembly(original);
using var runtime = AssemblyDefinition.ReadAssembly(helper);
if (assembly.Name.HasPublicKey)
    throw new InvalidOperationException("İmzalı eklenti değiştirilemez.");
var module = assembly.MainModule;
var form = module.GetType("SolidWorksCopilot.MainForm")
    ?? throw new InvalidOperationException("Co-Pilot sohbet formu bulunamadı.");
var send = form.Methods.Single(m => m.Name == "Send" && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.Void");
var input = form.Fields.Single(f => f.Name == "_commandBox" && f.FieldType.FullName == "System.Windows.Forms.TextBox");
var planner = form.Fields.Single(f => f.Name == "_plannerWorker" && f.FieldType.FullName == "System.ComponentModel.BackgroundWorker");
var ask = form.Methods.Single(m => m.Name == "get_IsAskMode" && m.ReturnType.FullName == "System.Boolean");
var hook = runtime.MainModule.GetType("Pronom.Copilot.Odoo.DelikliPlaka").Methods.Single(m => m.Name == "TryHandle");
var il = send.Body.GetILProcessor();
var first = send.Body.Instructions[0];
if (send.Body.ExceptionHandlers.Any(handler => handler.TryStart == first))
    throw new InvalidOperationException("Sohbet komutu beklenen yapıda değil.");
foreach (var instruction in new[] {
    Instruction.Create(OpCodes.Ldarg_0),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, input),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, ask),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, planner),
    Instruction.Create(OpCodes.Call, module.ImportReference(hook)),
    Instruction.Create(OpCodes.Brfalse, first), Instruction.Create(OpCodes.Ret)
})
    il.InsertBefore(first, instruction);
send.Body.MaxStackSize = Math.Max(send.Body.MaxStackSize, 4);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
assembly.Write(output);
using var check = AssemblyDefinition.ReadAssembly(output);
var patched = check.MainModule.GetType(form.FullName).Methods.Single(m => m.FullName == send.FullName);
if (patched.Body.Instructions[7].Operand is not MethodReference target || target.FullName != hook.FullName ||
    patched.Body.Instructions[8].Operand != patched.Body.Instructions[10])
    throw new InvalidOperationException("Sohbet bağlantısı doğrulanamadı.");
Console.WriteLine($"Co-Pilot sohbet bağlantısı doğrulandı: {Path.GetFileName(output)}");
