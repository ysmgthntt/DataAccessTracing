using BenchmarkDotNet.Running;

// 実行例: dotnet run -c Release -f net11.0 -- --filter "*" --inProcess
//         dotnet run -c Release -f net472 -- --filter "*"
// BenchmarkDotNet 0.15.8 は .NET 11 を認識できず、別プロセスでの実行の検証で失敗するため、net11.0 では --inProcess を指定する。
// 引数なしで実行すると、実行するベンチマークを対話的に選択できる。
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
