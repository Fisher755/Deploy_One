using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace SimpleDeployer
{
    class Program
    {
        static int Main(string[] args)
        {
            try
            {
                var parser = new ArgumentParser();
                var config = parser.Parse(args);

                var deployer = new Deployer(config);
                return deployer.Run() ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Fatal error: {ex.Message}");
                return 1;
            }
        }
    }

    public class DeployConfig
    {
        public string ProjectPath { get; set; }
        public string BuildCommand { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string DeployPath { get; set; }
        public string BuildOutputPath { get; set; }
    }

    public class ArgumentParser
    {
        public DeployConfig Parse(string[] args)
        {
            if (args.Length == 0)
            {
                throw new ArgumentException("Usage: deployer [project-path] [build-command] [host] [username] [password] [deploy-path]");
            }

            return new DeployConfig
            {
                ProjectPath = args[0],
                BuildCommand = args.Length > 1 ? args[1] : "dotnet publish -c Release -o ./publish",
                Host = args.Length > 2 ? args[2] : "localhost",
                Port = args.Length > 3 && int.TryParse(args[3], out int port) ? port : 22,
                Username = args.Length > 4 ? args[4] : "root",
                Password = args.Length > 5 ? args[5] : "",
                DeployPath = args.Length > 6 ? args[6] : "/var/www/app",
                BuildOutputPath = "./deploy-package"
            };
        }
    }

    public class Deployer
    {
        private readonly DeployConfig _config;

        public Deployer(DeployConfig config)
        {
            _config = config;
        }

        public bool Run()
        {
            Console.WriteLine("Starting deployment process...");

            if (!BuildProject()) return false;
            if (!CreatePackage()) return false;
            if (!DeployToServer()) return false;

            Console.WriteLine("Deployment completed successfully!");
            return true;
        }

        private bool BuildProject()
        {
            try
            {
                Console.WriteLine($"Building project: {_config.BuildCommand}");

                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "/bin/bash",
                        Arguments = $"-c \"{_config.BuildCommand}\"",
                        WorkingDirectory = _config.ProjectPath,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false
                    }
                };

                process.Start();
                process.WaitForExit();

                if (process.ExitCode != 0)
                {
                    Console.WriteLine($"Build failed: {process.StandardError.ReadToEnd()}");
                    return false;
                }

                Console.WriteLine("Build completed successfully");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Build error: {ex.Message}");
                return false;
            }
        }

        private bool CreatePackage()
        {
            try
            {
                var outputDir = Path.Combine(_config.ProjectPath, _config.BuildOutputPath);
                if (Directory.Exists(outputDir))
                    Directory.Delete(outputDir, true);

                Directory.CreateDirectory(outputDir);

                var publishDir = Path.Combine(_config.ProjectPath, "publish");
                if (!Directory.Exists(publishDir))
                {
                    Console.WriteLine("Publish directory not found");
                    return false;
                }

                var zipPath = Path.Combine(outputDir, "deploy-package.zip");
                ZipFile.CreateFromDirectory(publishDir, zipPath);

                Console.WriteLine($"Package created: {zipPath}");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Package creation error: {ex.Message}");
                return false;
            }
        }

        private bool DeployToServer()
        {
            using var client = new SshClient(_config.Host, _config.Port, _config.Username, _config.Password);
            try
            {
                Console.WriteLine($"Connecting to {_config.Host}...");
                client.Connect();

                // Create deploy directory
                ExecuteRemoteCommand(client, $"mkdir -p {_config.DeployPath}");

                // Upload package
                var localPath = Path.Combine(_config.ProjectPath, _config.BuildOutputPath, "deploy-package.zip");
                using var scp = new ScpClient(_config.Host, _config.Port, _config.Username, _config.Password);
                scp.Connect();

                Console.WriteLine("Uploading package...");
                scp.Upload(new FileInfo(localPath), $"{_config.DeployPath}/deploy-package.zip");

                // Extract and cleanup
                ExecuteRemoteCommand(client, $"unzip -o {_config.DeployPath}/deploy-package.zip -d {_config.DeployPath}");
                ExecuteRemoteCommand(client, $"rm {_config.DeployPath}/deploy-package.zip");

                // Optional: restart service
                ExecuteRemoteCommand(client, $"sudo systemctl restart myapp.service");

                client.Disconnect();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Deployment error: {ex.Message}");
                return false;
            }
        }

        private string ExecuteRemoteCommand(SshClient client, string command)
        {
            Console.WriteLine($"[REMOTE] {command}");
            var cmd = client.CreateCommand(command);
            var result = cmd.Execute();

            if (cmd.ExitStatus != 0)
                throw new Exception($"Command failed: {result}\nError: {cmd.Error}");

            return result;
        }
    }
}