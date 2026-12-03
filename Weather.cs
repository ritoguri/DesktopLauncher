using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public sealed class WeatherLocation
{
    public string Name;
    public double Latitude;
    public double Longitude;
    public override string ToString() { return Name; }
}

internal static class WeatherForecast
{
    internal static DateTime Today { get { return DateTime.UtcNow.AddHours(9).Date; } }

    internal static WeatherLocation[] Search(string name)
    {
        var root = Download("https://geocoding-api.open-meteo.com/v1/search?count=12&language=ja&countryCode=JP&name="
            + Uri.EscapeDataString(name));
        object results;
        if (!root.TryGetValue("results", out results)) return new WeatherLocation[0];
        var locations = new List<WeatherLocation>();
        foreach (Dictionary<string, object> row in (object[])results)
        {
            string city = (string)row["name"];
            object prefecture;
            string region = row.TryGetValue("admin1", out prefecture) ? prefecture as string : null;
            locations.Add(new WeatherLocation {
                Name = String.IsNullOrEmpty(region) || region == city ? city : city + "（" + region + "）",
                Latitude = Convert.ToDouble(row["latitude"], CultureInfo.InvariantCulture),
                Longitude = Convert.ToDouble(row["longitude"], CultureInfo.InvariantCulture)
            });
        }
        return locations.ToArray();
    }

    internal static string[] NextTwoDays(WeatherLocation location, DateTime today)
    {
        string url = String.Format(CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=Asia%2FTokyo&start_date={2:yyyy-MM-dd}&end_date={3:yyyy-MM-dd}",
            location.Latitude, location.Longitude, today, today.AddDays(1));
        return FormatDays(Download(url), today);
    }

    internal static string[] FormatDays(Dictionary<string, object> root, DateTime today)
    {
        var daily = (Dictionary<string, object>)root["daily"];
        var dates = (object[])daily["time"];
        var codes = (object[])daily["weather_code"];
        var highs = (object[])daily["temperature_2m_max"];
        var lows = (object[])daily["temperature_2m_min"];
        var rain = (object[])daily["precipitation_probability_max"];
        var lines = new string[2];
        for (int day = 0; day < lines.Length; day++)
        {
            string date = today.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int index = Array.IndexOf(dates, date);
            if (index < 0) throw new InvalidDataException("Forecast day is missing.");
            lines[day] = String.Format(CultureInfo.InvariantCulture, "{0}  {1}  {2} / {3}  降水 {4}",
                day == 0 ? "今日" : "明日", Condition(codes[index]), FormatValue(highs[index], "℃"),
                FormatValue(lows[index], "℃"), FormatValue(rain[index], "%"));
        }
        return lines;
    }

    private static Dictionary<string, object> Download(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Timeout = request.ReadWriteTimeout = 10000;
        using (var response = request.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(reader.ReadToEnd());
    }

    private static string FormatValue(object value, string unit)
    {
        return value == null ? "–" : Convert.ToDouble(value, CultureInfo.InvariantCulture)
            .ToString("0", CultureInfo.InvariantCulture) + unit;
    }

    private static string Condition(object value)
    {
        if (value == null) return "不明";
        switch (Convert.ToInt32(value, CultureInfo.InvariantCulture))
        {
            case 0: return "快晴";
            case 1: return "晴れ";
            case 2: case 3: return "くもり";
            case 45: case 48: return "霧";
            case 51: case 53: case 55: case 56: case 57: return "小雨";
            case 61: case 63: case 65: case 66: case 67: case 80: case 81: case 82: return "雨";
            case 71: case 73: case 75: case 77: case 85: case 86: return "雪";
            case 95: case 96: case 99: return "雷雨";
            default: return "不明";
        }
    }
}

public partial class Launcher
{
    private readonly Panel weatherPanel = new Panel();
    private readonly Label weatherToday = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label weatherTomorrow = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private Button weatherLocationButton;
    private WeatherLocation weatherLocation;
    private int WeatherPanelHeight { get { return weatherLocation == null ? 32 : 86; } }
    private bool weatherLoading;
    private DateTime weatherRequestDate;
    private DateTime nextWeatherRefresh;
    private string WeatherFile { get { return Path.Combine(Path.GetDirectoryName(file), "weather-location.xml"); } }

    private void SetupWeather()
    {
        weatherLocation = ReadLayout<WeatherLocation>(WeatherFile, null);
        weatherPanel.Visible = false;
        weatherLocationButton = MakeButton("", 180);
        weatherLocationButton.Height = 28;
        weatherLocationButton.TextAlign = ContentAlignment.MiddleLeft;
        weatherLocationButton.AutoEllipsis = true;
        weatherLocationButton.Click += delegate { if (!arrangingShortcuts) EditWeatherLocation(); };
        var attribution = new LinkLabel {
            Text = "Open-Meteo", AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        attribution.Location = new Point(240, 65);
        weatherPanel.Width = 330;
        attribution.LinkClicked += delegate { System.Diagnostics.Process.Start("https://open-meteo.com/"); };
        weatherPanel.Controls.AddRange(new Control[] { weatherLocationButton, weatherToday, weatherTomorrow, attribution });
        content.Controls.Add(weatherPanel);
        weatherToday.SetBounds(0, 28, 330, 20);
        weatherTomorrow.SetBounds(0, 47, 330, 20);
        weatherToday.Anchor = weatherTomorrow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        ResetWeatherText();
    }

    private void ResetWeatherText()
    {
        weatherLocationButton.Text = weatherLocation == null ? "天気の地域を設定" : weatherLocation.Name + " ▾";
        weatherToday.Text = weatherLocation == null ? "" : "天気を取得中…";
        weatherTomorrow.Text = "";
    }

    private void EditWeatherLocation()
    {
        using (var dialog = new Form {
            Text = "天気の地域を設定", ClientSize = new Size(410, 260),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent
        })
        using (var loader = new System.ComponentModel.BackgroundWorker())
        {
            var query = new TextBox { Location = new Point(12, 12), Width = 303 };
            var search = new Button { Text = "検索", Location = new Point(325, 10), Width = 73 };
            var status = new Label { Text = "日本の市区町村名を入力してください。", Location = new Point(12, 42), Width = 386 };
            var results = new ListBox { Location = new Point(12, 64), Size = new Size(386, 145) };
            var save = new Button { Text = "この地域に設定", Location = new Point(275, 221), Width = 123, Enabled = false };
            dialog.Controls.AddRange(new Control[] { query, search, status, results, save });
            dialog.AcceptButton = search;
            loader.DoWork += delegate(object sender, System.ComponentModel.DoWorkEventArgs e) {
                e.Result = WeatherForecast.Search((string)e.Argument);
            };
            loader.RunWorkerCompleted += delegate(object sender, System.ComponentModel.RunWorkerCompletedEventArgs e) {
                if (dialog.IsDisposed || !dialog.Visible) return;
                search.Enabled = true;
                if (e.Error != null)
                {
                    status.Text = "検索できませんでした。接続を確認してください。";
                    return;
                }
                var matches = (WeatherLocation[])e.Result;
                results.Items.AddRange(matches);
                status.Text = matches.Length == 0 ? "見つかりませんでした。市名やローマ字で検索してください。" : "地域を選んでください。";
                if (matches.Length != 0) results.SelectedIndex = 0;
            };
            search.Click += delegate {
                string name = query.Text.Trim();
                if (name.Length < 2 || loader.IsBusy) return;
                search.Enabled = false;
                results.Items.Clear();
                status.Text = "検索中…";
                loader.RunWorkerAsync(name);
            };
            results.SelectedIndexChanged += delegate { save.Enabled = results.SelectedIndex >= 0; };
            save.Click += delegate {
                var candidate = results.SelectedItem as WeatherLocation;
                if (candidate == null || !WriteXml(WeatherFile, candidate)) return;
                weatherLocation = candidate;
                dialog.DialogResult = DialogResult.OK;
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
        }
        nextWeatherRefresh = DateTime.MinValue;
        weatherRequestDate = DateTime.MinValue;
        ResetWeatherText();
        LayoutPane(paneSize);
        RefreshWeather();
    }

    private async void RefreshWeather()
    {
        if (weatherLocation == null || weatherLoading || compact || !Visible || section != "カレンダー") return;
        DateTime today = WeatherForecast.Today;
        if (weatherRequestDate == today && DateTime.UtcNow < nextWeatherRefresh) return;
        if (weatherRequestDate != today) ResetWeatherText();
        weatherRequestDate = today;
        weatherLoading = true;
        var location = weatherLocation;
        string[] forecast = null;
        try
        {
            forecast = await Task.Run(() => WeatherForecast.NextTwoDays(location, today));
        }
        catch (Exception) { }
        finally { weatherLoading = false; }
        if (IsDisposed || exiting || location != weatherLocation || today != WeatherForecast.Today) return;
        nextWeatherRefresh = DateTime.UtcNow.AddMinutes(forecast == null ? 5 : 30);
        if (forecast == null)
        {
            if (weatherTomorrow.Text.Length == 0) weatherToday.Text = "天気を取得できませんでした";
            return;
        }
        weatherToday.Text = forecast[0];
        weatherTomorrow.Text = forecast[1];
    }
}
