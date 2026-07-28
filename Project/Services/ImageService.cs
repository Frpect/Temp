using Microsoft.Extensions.Options;
using Project.ApplicationLogic.DTOs;
using System.Net.Http.Json;

namespace Project.ApplicationLogic.Service
{
    public class ImageService : IImageService
    {
        private readonly HttpClient _httpClient;
        private readonly CloudinarySettings _settings;

        public ImageService(HttpClient httpClient, IOptions<CloudinarySettings> settings)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
        }

        public async Task<string> UploadImageAsync(IFormFile file)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException("File is empty");

            if (string.IsNullOrWhiteSpace(_settings.CloudName))
                throw new InvalidOperationException("Cloudinary CloudName is not configured");

            if (string.IsNullOrWhiteSpace(_settings.UploadPreset))
                throw new InvalidOperationException("Cloudinary UploadPreset is not configured");

            if (string.IsNullOrWhiteSpace(file.ContentType) || !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Only image files are supported");

            var url = $"https://api.cloudinary.com/v1_1/{_settings.CloudName}/image/upload";

            using var content = new MultipartFormDataContent();
            var fileStream = file.OpenReadStream();
            var streamContent = new StreamContent(fileStream);
            streamContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(file.ContentType);
            content.Add(streamContent, "file", file.FileName);
            content.Add(new StringContent(_settings.UploadPreset.Trim()), "upload_preset");

            var response = await _httpClient.PostAsync(url, content);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync();
                throw new Exception($"Cloudinary upload failed ({(int)response.StatusCode}): {error}. CloudName={_settings.CloudName}, UploadPreset={_settings.UploadPreset}");
            }

            var result = await response.Content.ReadFromJsonAsync<CloudinaryResponse>();
            if (string.IsNullOrWhiteSpace(result?.SecureUrl))
                throw new Exception("Cloudinary upload succeeded but secure_url was empty");

            return result.SecureUrl;
        }

        private class CloudinaryResponse
        {
            [System.Text.Json.Serialization.JsonPropertyName("secure_url")]
            public string SecureUrl { get; set; } = string.Empty;
        }
    }
}
