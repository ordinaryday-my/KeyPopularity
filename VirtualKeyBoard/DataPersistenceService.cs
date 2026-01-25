using Newtonsoft.Json;
using System.IO;
using System.Windows;


namespace VirtualKeyBoard;

public class DataPersistenceService
{
     // 数据存储路径（AppData目录，避免权限问题）
        private static readonly string _dataFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WpfVirtualKeyboard",
            "keyCountData.json"
        );

        /// <summary>
        /// 保存用户数据到JSON文件
        /// </summary>
        /// <param name="data">要保存的数据</param>
        public static void SaveUserData(UserDataModel data)
        {
            try
            {
                // 创建目录（如果不存在）
                string directory = Path.GetDirectoryName(_dataFilePath);
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // 序列化JSON（格式化输出，便于查看）
                string json = JsonConvert.SerializeObject(data, Formatting.Indented);

                // 写入文件（覆盖原有内容）
                File.WriteAllText(_dataFilePath, json);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"保存数据失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 从JSON文件加载用户数据
        /// </summary>
        /// <returns>加载的数据（文件不存在则返回空模型）</returns>
        public static UserDataModel LoadUserData()
        {
            try
            {
                // 文件不存在则返回空模型
                if (!File.Exists(_dataFilePath))
                {
                    return new UserDataModel();
                }

                // 读取文件并反序列化
                string json = File.ReadAllText(_dataFilePath);
                return JsonConvert.DeserializeObject<UserDataModel>(json) ?? new UserDataModel();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"加载数据失败：{ex.Message}\n将使用空数据", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                return new UserDataModel();
            }
        }

        /// <summary>
        /// 获取数据文件路径（便于调试）
        /// </summary>
        public static string GetDataFilePath()
        {
            return _dataFilePath;
        }
}