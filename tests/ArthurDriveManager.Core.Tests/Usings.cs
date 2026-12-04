global using Microsoft.VisualStudio.TestTools.UnitTesting;

// 看顧服務的測試用「最多等兩秒」確認非同步的接續；一起平行跑的話，忙的時候可能誤判，所以依序執行。
[assembly: DoNotParallelize]
