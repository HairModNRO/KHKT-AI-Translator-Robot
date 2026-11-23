class Connection {
  const Connection(this.baseUrl, this.key);

  final String baseUrl;
  final String key;

  static String normalize(String input) {
    var s = input.trim();
    while (s.endsWith('/')) {
      s = s.substring(0, s.length - 1);
    }
    if (!s.startsWith('http://') && !s.startsWith('https://')) s = 'http://$s';
    return s;
  }

  Uri api(String path, [Map<String, String> query = const {}]) {
    final uri = Uri.parse('$baseUrl$path');
    return query.isEmpty ? uri : uri.replace(queryParameters: query);
  }

  Uri get liveUri {
    final uri = Uri.parse(baseUrl);
    return uri.replace(
      scheme: uri.scheme == 'https' ? 'wss' : 'ws',
      path: '/ws/app',
      queryParameters: {'key': key},
    );
  }
}
