using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace SimpleReportCheck
{
    // Simple model to hold our data
    public class Report
    {
        public string Name { get; set; }
        public string SourceFile { get; set; }
        public bool[] Flags { get; set; }
    }

    public partial class MainWindow : Window
    {
        // This list acts as our "Cache" so we don't read files during search
        private List<Report> _allLoadedCSV = new List<Report>();
        private readonly string[] _targetBoolHeaders =
        {
            "isactive"
        };

        public MainWindow()
        {
            InitializeComponent();
        }

        private async void BtnLoad_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Multiselect = true, // Allow selecting multiple files
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                Title = "Select one or more CSV files"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                StatusText.Text = "Loading ...";
                GenerateDynamicColumns();

                try
                {
                    // OPTIMIZATION: Run file reading on a background thread
                    // to keep the UI responsive.
                    string[] files = openFileDialog.FileNames;

                    _allLoadedCSV = await Task.Run(() => LoadAllFiles(files));

                    // Bind to UI
                    ResultsGrid.ItemsSource = _allLoadedCSV;

                    StatusText.Text = $"Loaded {_allLoadedCSV.Count} names from {files.Length} files.";
                    SearchBox.IsEnabled = true;
                    //SearchBox.Focus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error: {ex.Message}");
                    StatusText.Text = "Error loading files.";
                }
            }
        }

        // Generate columns dynamically
        private void GenerateDynamicColumns()
        {
            // Clear Existing columns to prevent duplicates
            ResultsGrid.Columns.Clear();
            // 1. Add name column
            ResultsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Name",
                Binding = new Binding("Name"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });

            // 2. Add Dynamic Boolean Columns
            for (int i = 0; i < _targetBoolHeaders.Length; i++)
            {
                // Capitalize first letter for display
                string headerTitle = char.ToUpper(_targetBoolHeaders[i][0]) +
                    _targetBoolHeaders[i].Substring(1);
                // Binding trick: bind to the specific index of the array
                var col = new DataGridCheckBoxColumn { 
                    Header = headerTitle,
                    Binding = new Binding($"Flags[{i}]"),
                    Width = 80
                };
                ResultsGrid.Columns.Add(col);
            }

            // 3. Add Source File Column
            ResultsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Source File",
                Binding = new Binding("SourceFile"),
                Width = 150
            });
        }

        // The Search Logic
        private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            string query = SearchBox.Text.Trim();

            if (string.IsNullOrEmpty(query))
            {
                // If search is empty, show everything
                ResultsGrid.ItemsSource = _allLoadedCSV;
            }
            else
            {
                // OPTIMIZATION: Filter the in-memory list using LINQ
                // Case-insensitive check
                var filteredList = _allLoadedCSV
                    .Where(p => p.Name != null &&
                                p.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();

                ResultsGrid.ItemsSource = filteredList;
            }
        }

        // The File Reading Logic
        private List<Report> LoadAllFiles(string[] filePaths)
        {
            var tempList = new List<Report>();
            var errors = new List<string>();

            foreach (var path in filePaths)
            {
                try
                {
                    using (var reader = new StreamReader(path))
                    {
                        if (reader.EndOfStream) continue;

                        var headerLine = reader.ReadLine();
                        if (string.IsNullOrWhiteSpace(headerLine)) continue;

                        // 1. Detect Delimiter (; or ,)
                        char delimiter = headerLine.Contains(";") && !headerLine.Contains(",") ? ';' : ',';

                        var rawHeaders = headerLine.Split(delimiter);

                        // 2. Find Indexes for all columns
                        int nameIndex = -1;
                        // Create an array to hold the CSV column index for each boolean target
                        int[] boolColumnIndices = new int[_targetBoolHeaders.Length];

                        for (int k=0; k<boolColumnIndices.Length; k++)
                        {
                            boolColumnIndices[k] = -1;
                        }

                        for (int m=0; m < rawHeaders.Length; m++)
                        {
                            string h = rawHeaders[m].Trim(' ', '"', '\'').ToLower();
                            if (h == "name") nameIndex = m;
                            else
                            {
                                // Check if this header matches one of our boolean targets
                                for (int n=0; n<_targetBoolHeaders.Length; n++)
                                {
                                    if (h == _targetBoolHeaders[n]) boolColumnIndices[n] = m;
                                }
                            }
                        }

                        if (nameIndex == -1)
                        {
                            errors.Add($"{System.IO.Path.GetFileName(path)}: Missing 'Name' column.");
                            continue;
                        }

                        // 3. Read Data
                        while (!reader.EndOfStream)
                        {
                            var line = reader.ReadLine();
                            if (string.IsNullOrWhiteSpace(line)) continue;

                            var cols = line.Split(delimiter);

                            // Ensure we have enough columns to read the Name
                            if (cols.Length > nameIndex)
                            {
                                var p = new Report();

                                // Get Name
                                p.Name = cols[nameIndex].Trim(' ', '"', '\'');
                                // Get source file
                                p.SourceFile = System.IO.Path.GetFileName(path);
                                // Initialize the array based on how many targets we defined
                                p.Flags = new bool[_targetBoolHeaders.Length];
                                // Loop through our targets and grab values from csv
                                for (int j=0; j<_targetBoolHeaders.Length; j++)
                                {
                                    int csvIndex = boolColumnIndices[j];
                                    // if this CSV had the column and the row has data for it
                                    if (csvIndex != -1 && cols.Length > csvIndex)
                                    {
                                        p.Flags[j] = ParseBool(cols[csvIndex]);
                                    }
                                    else
                                    {
                                        // No data (column missing in CSV)
                                        p.Flags[j] = false;
                                    }
                                }
                               
                                tempList.Add(p);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{System.IO.Path.GetFileName(path)}: {ex.Message}");
                }
            }

            if (errors.Count > 0)
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    MessageBox.Show("Warnings:\n" + string.Join("\n", errors), "Load Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                });
            }

            return tempList;
        }

        // HELPER FUNCTION: robustly converts string to bool
        private bool ParseBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            // Remove quotes and spaces, convert to lowercase
            string v = value.Trim(' ', '"', '\'').ToLower();

            // Check for common True values
            return v == "1" || v == "true" || v == "yes" || v == "y";
        }
    }
}