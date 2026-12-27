using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="StagedFileCommitter"/> のステージングディレクトリの作成・一括反映・巻き戻し・後始末を検証する
    /// </summary>
    public sealed class StagedFileCommitterTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 保存先フォルダー内に隠しフォルダーのステージングディレクトリを作成することを検証する
        /// </summary>
        [Fact]
        public void Create_ExistingFolder_CreatesHiddenStagingDirectoryInFolder()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory + Path.DirectorySeparatorChar))
                {
                    Assert.Equal(outputDirectory, committer.FolderPath);
                    Assert.Equal(outputDirectory, Path.GetDirectoryName(committer.StagingDirectory));
                    Assert.StartsWith(StagedFileCommitter.StagingDirectoryPrefix, Path.GetFileName(committer.StagingDirectory), StringComparison.Ordinal);
                    Assert.True(new DirectoryInfo(committer.StagingDirectory).Attributes.HasFlag(FileAttributes.Hidden));
                }
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 保存先フォルダーのパスが空の場合は ArgumentException になることを検証する
        /// </summary>
        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        public void Create_BlankFolderPath_ThrowsArgumentException(string folderPath)
        {
            Assert.Throws<ArgumentException>(() => StagedFileCommitter.Create(folderPath));
        }

        /// <summary>
        /// 反映するとステージング済みファイルを保存先へ移し、既存の同名ファイルを上書きし、破棄でステージングディレクトリを残さないことを検証する
        /// </summary>
        [Fact]
        public void Commit_StagedFiles_MovesFilesAndOverwritesExistingFiles()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string existingPath = Path.Combine(outputDirectory, "a.txt");
            File.WriteAllText(existingPath, "old");

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "b.txt"), "new-b");

                    committer.Commit(new[] { "a.txt", "b.txt" });
                }

                Assert.Equal("new-a", File.ReadAllText(existingPath));
                Assert.Equal("new-b", File.ReadAllText(Path.Combine(outputDirectory, "b.txt")));
                Assert.Equal(2, Directory.GetFiles(outputDirectory).Length);
                Assert.Empty(Directory.GetDirectories(outputDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 読み取り専用の既存ファイルを上書きしても、退避フォルダーとステージングディレクトリを残さないことを検証する
        /// </summary>
        [Fact]
        public void Commit_ReadOnlyExistingFile_OverwritesAndLeavesNoWorkDirectories()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string existingPath = Path.Combine(outputDirectory, "a.txt");
            File.WriteAllText(existingPath, "old");
            File.SetAttributes(existingPath, FileAttributes.ReadOnly);

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");
                    committer.Commit(new[] { "a.txt" });
                }

                Assert.Equal("new-a", File.ReadAllText(existingPath));
                Assert.Empty(Directory.GetDirectories(outputDirectory));
            }
            finally
            {
                ClearReadOnlyAttributes(outputDirectory);
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 反映が途中で失敗した場合、配置済みのファイルを削除して既存ファイルを元に戻すことを検証する
        /// </summary>
        [Fact]
        public void Commit_FailsMidway_RollsBackInstalledFilesAndRestoresExistingFiles()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string existingPath = Path.Combine(outputDirectory, "a.txt");
            File.WriteAllText(existingPath, "keep-me");

            // 2 つ目の反映先をディレクトリにして、1 つ目の反映後に失敗させる
            string blockingDirectory = Path.Combine(outputDirectory, "b.txt");
            Directory.CreateDirectory(blockingDirectory);

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "b.txt"), "new-b");
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "c.txt"), "new-c");

                    Assert.ThrowsAny<IOException>(() => committer.Commit(new[] { "a.txt", "b.txt", "c.txt" }));
                }

                Assert.Equal("keep-me", File.ReadAllText(existingPath));
                Assert.Equal(new[] { existingPath }, Directory.GetFiles(outputDirectory));
                Assert.Equal(new[] { blockingDirectory }, Directory.GetDirectories(outputDirectory));
                Assert.Empty(Directory.GetFileSystemEntries(blockingDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 配置済みのファイルが開かれていて元に戻せない場合、破棄後も退避した既存ファイルを残して場所を伝えることを検証する
        /// </summary>
        [Fact]
        public void Commit_RollbackFails_KeepsBackupAndReportsItsLocation()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string existingPath = Path.Combine(outputDirectory, "a.txt");
            File.WriteAllText(existingPath, "keep-me");
            FileStream lockingStream = null;

            try
            {
                string backupDirectory;
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    backupDirectory = committer.BackupDirectory;
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");

                    // 1 つ目の配置後、2 つ目へ進む前に配置済みのファイルを開いて、失敗と巻き戻しの失敗を起こす
                    IEnumerable<string> FileNames()
                    {
                        yield return "a.txt";
                        lockingStream = new FileStream(existingPath, FileMode.Open, FileAccess.Read, FileShare.None);
                        yield return "missing.txt";
                    }

                    IOException exception = Assert.Throws<IOException>(() => committer.Commit(FileNames()));
                    Assert.Contains(backupDirectory, exception.Message, StringComparison.Ordinal);
                    Assert.IsType<FileNotFoundException>(exception.InnerException);
                }

                Assert.Equal("keep-me", File.ReadAllText(Path.Combine(backupDirectory, "a.txt")));
                Assert.Equal(new[] { backupDirectory }, Directory.GetDirectories(outputDirectory));
            }
            finally
            {
                lockingStream?.Dispose();
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// ステージング済みファイルが欠けている場合は FileNotFoundException になり、保存先を変えないことを検証する
        /// </summary>
        [Fact]
        public void Commit_MissingStagedFile_ThrowsFileNotFoundExceptionAndKeepsFolderUnchanged()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string existingPath = Path.Combine(outputDirectory, "a.txt");
            File.WriteAllText(existingPath, "keep-me");

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");

                    FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() => committer.Commit(new[] { "a.txt", "missing.txt" }));
                    Assert.Equal(Path.Combine(committer.StagingDirectory, "missing.txt"), exception.FileName);
                }

                Assert.Equal("keep-me", File.ReadAllText(existingPath));
                Assert.Equal(new[] { existingPath }, Directory.GetFiles(outputDirectory));
                Assert.Empty(Directory.GetDirectories(outputDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 反映済みのインスタンスで再度反映すると InvalidOperationException になることを検証する
        /// </summary>
        [Fact]
        public void Commit_AlreadyCommitted_ThrowsInvalidOperationException()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    committer.Commit(Array.Empty<string>());

                    Assert.Throws<InvalidOperationException>(() => committer.Commit(Array.Empty<string>()));
                }
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 破棄後に反映すると ObjectDisposedException になることを検証する
        /// </summary>
        [Fact]
        public void Commit_AfterDispose_ThrowsObjectDisposedException()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();

            try
            {
                StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory);
                committer.Dispose();

                Assert.Throws<ObjectDisposedException>(() => committer.Commit(Array.Empty<string>()));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 反映せずに破棄すると、この保存で作成したフォルダーを残さないことを検証する
        /// </summary>
        [Fact]
        public void Dispose_WithoutCommitInMissingFolder_RemovesCreatedDirectories()
        {
            string baseDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string outputDirectory = Path.Combine(baseDirectory, "nested", "output");

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");
                    Assert.True(Directory.Exists(outputDirectory));
                }

                Assert.True(Directory.Exists(baseDirectory));
                Assert.Empty(Directory.GetFileSystemEntries(baseDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(baseDirectory);
            }
        }

        /// <summary>
        /// 反映せずに破棄しても、作成したフォルダーに他のファイルがあれば残すことを検証する
        /// </summary>
        [Fact]
        public void Dispose_WithoutCommitWhenCreatedFolderIsNotEmpty_KeepsFolder()
        {
            string baseDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string nestedDirectory = Path.Combine(baseDirectory, "nested");
            string outputDirectory = Path.Combine(nestedDirectory, "output");
            string otherFilePath = Path.Combine(nestedDirectory, "other.txt");

            try
            {
                using (StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(otherFilePath, "other");
                }

                Assert.False(Directory.Exists(outputDirectory));
                Assert.True(File.Exists(otherFilePath));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(baseDirectory);
            }
        }

        /// <summary>
        /// 反映後に破棄すると、作成したフォルダーと反映したファイルを残し、ステージングディレクトリだけを削除することを検証する
        /// </summary>
        [Fact]
        public void Dispose_AfterCommitInMissingFolder_KeepsCreatedDirectories()
        {
            string baseDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string outputDirectory = Path.Combine(baseDirectory, "nested", "output");

            try
            {
                using (StagedFileCommitter committer = StagedFileCommitter.Create(outputDirectory))
                {
                    File.WriteAllText(Path.Combine(committer.StagingDirectory, "a.txt"), "new-a");
                    committer.Commit(new[] { "a.txt" });
                }

                Assert.Equal(new[] { Path.Combine(outputDirectory, "a.txt") }, Directory.GetFiles(outputDirectory));
                Assert.Empty(Directory.GetDirectories(outputDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(baseDirectory);
            }
        }

        /// <summary>
        /// 反映せずに破棄しても、既に存在した保存先フォルダーは削除しないことを検証する
        /// </summary>
        [Fact]
        public void Dispose_WithoutCommitInExistingFolder_KeepsFolder()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();

            try
            {
                using (StagedFileCommitter.Create(outputDirectory))
                {
                }

                Assert.True(Directory.Exists(outputDirectory));
                Assert.Empty(Directory.GetFileSystemEntries(outputDirectory));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 作成時に、GUID 形式の名前で基準時刻より古いステージングディレクトリだけを削除することを検証する
        /// </summary>
        [Fact]
        public void TryDeleteStaleStagingDirectories_MixedDirectories_DeletesOnlyOldGuidNamedDirectories()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string staleDirectory = Path.Combine(outputDirectory, StagedFileCommitter.StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));
            string recentDirectory = Path.Combine(outputDirectory, StagedFileCommitter.StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));
            string otherNameDirectory = Path.Combine(outputDirectory, StagedFileCommitter.StagingDirectoryPrefix + "keep");
            string unrelatedDirectory = Path.Combine(outputDirectory, "user-folder");
            DateTime now = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
            foreach (string directory in new[] { staleDirectory, recentDirectory, otherNameDirectory, unrelatedDirectory })
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "page_1.png"), "x");
                Directory.SetLastWriteTimeUtc(directory, now.AddDays(-2));
            }

            Directory.SetLastWriteTimeUtc(recentDirectory, now.AddHours(-1));

            try
            {
                StagedFileCommitter.TryDeleteStaleStagingDirectories(outputDirectory, TimeSpan.FromHours(24), now);

                Assert.Equal(
                    new[] { otherNameDirectory, recentDirectory, unrelatedDirectory }.OrderBy(path => path, StringComparer.OrdinalIgnoreCase),
                    Directory.GetDirectories(outputDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            }
            finally
            {
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 読み取り専用のファイルが残る古いステージングディレクトリも削除することを検証する
        /// </summary>
        [Fact]
        public void TryDeleteStaleStagingDirectories_ReadOnlyFile_DeletesDirectory()
        {
            string outputDirectory = PdfTestAssetFactory.CreateTempOutputDirectory();
            string staleDirectory = Path.Combine(outputDirectory, StagedFileCommitter.StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));
            string readOnlyPath = Path.Combine(staleDirectory, "page_1.png.bak");
            DateTime now = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
            Directory.CreateDirectory(staleDirectory);
            File.WriteAllText(readOnlyPath, "x");
            File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);
            Directory.SetLastWriteTimeUtc(staleDirectory, now.AddDays(-2));

            try
            {
                StagedFileCommitter.TryDeleteStaleStagingDirectories(outputDirectory, TimeSpan.FromHours(24), now);

                Assert.False(Directory.Exists(staleDirectory));
            }
            finally
            {
                ClearReadOnlyAttributes(outputDirectory);
                PdfTestAssetFactory.DeleteDirectoryIfExists(outputDirectory);
            }
        }

        /// <summary>
        /// 保存先フォルダーが存在しない場合は何もせず例外も送出しないことを検証する
        /// </summary>
        [Fact]
        public void TryDeleteStaleStagingDirectories_MissingFolder_DoesNothing()
        {
            string missingDirectory = Path.Combine(Path.GetTempPath(), $"pdf-converter-missing-{Guid.NewGuid():N}");

            StagedFileCommitter.TryDeleteStaleStagingDirectories(missingDirectory, TimeSpan.FromHours(24));

            Assert.False(Directory.Exists(missingDirectory));
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// テストが失敗しても後片付けできるよう、フォルダー内の読み取り専用属性を外す
        /// </summary>
        /// <param name="directoryPath">対象フォルダー</param>
        private static void ClearReadOnlyAttributes(string directoryPath)
        {
            foreach (string filePath in Directory.GetFiles(directoryPath, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                File.SetAttributes(filePath, FileAttributes.Normal);
            }
        }
    }
}
