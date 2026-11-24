const defaultRobotId = 'robot-01';

class RobotInfo {
  const RobotInfo({
    required this.id,
    required this.online,
    required this.state,
    required this.volume,
    required this.direction,
    this.target = 'en',
    this.pairA = 'vi',
    this.pairB = 'en',
    this.fw,
    this.boot,
  });

  factory RobotInfo.fromJson(Map<String, dynamic> j) => RobotInfo(
        id: j['id'] as String,
        online: j['online'] as bool,
        state: j['state'] as String,
        volume: j['volume'] as int,
        direction: j['direction'] as String,
        target: j['target'] as String? ?? 'en',
        pairA: j['pairA'] as String? ?? 'vi',
        pairB: j['pairB'] as String? ?? 'en',
        fw: j['fw'] as String?,
        boot: j['boot'] as String?,
      );

  final String id;
  final bool online;
  final String state;
  final int volume;
  final String direction;
  final String target;
  final String pairA;
  final String pairB;
  final String? fw;
  final String? boot;

  RobotSettings get settings =>
      RobotSettings(volume: volume, direction: direction, target: target, pairA: pairA, pairB: pairB);
}

class RobotSettings {
  const RobotSettings({
    required this.volume,
    required this.direction,
    this.target = 'en',
    this.pairA = 'vi',
    this.pairB = 'en',
  });

  factory RobotSettings.fromJson(Map<String, dynamic> j) => RobotSettings(
        volume: j['volume'] as int,
        direction: j['direction'] as String,
        target: j['target'] as String? ?? 'en',
        pairA: j['pairA'] as String? ?? 'vi',
        pairB: j['pairB'] as String? ?? 'en',
      );

  final int volume;
  final String direction;
  final String target;
  final String pairA;
  final String pairB;

  bool get viEnOnly => switch (direction) {
        'from-vi' => target == 'en',
        'pair' => {pairA, pairB}.containsAll(const ['vi', 'en']),
        _ => true,
      };
}

class TextResult {
  const TextResult({required this.sourceLang, required this.text, required this.targetLang, required this.translation});

  factory TextResult.fromJson(Map<String, dynamic> j) => TextResult(
        sourceLang: j['sourceLang'] as String,
        text: j['text'] as String,
        targetLang: j['targetLang'] as String,
        translation: j['translation'] as String,
      );

  final String sourceLang;
  final String text;
  final String targetLang;
  final String translation;
}

class RobotStatus {
  const RobotStatus({required this.robot, required this.online, required this.state, this.fw, this.boot});

  factory RobotStatus.fromJson(Map<String, dynamic> j) => RobotStatus(
        robot: j['robot'] as String,
        online: j['online'] as bool,
        state: j['state'] as String,
        fw: j['fw'] as String?,
        boot: j['boot'] as String?,
      );

  final String robot;
  final bool online;
  final String state;
  final String? fw;
  final String? boot;
}

class Utterance {
  const Utterance({
    this.id,
    required this.robot,
    required this.at,
    required this.srcLang,
    required this.srcText,
    required this.tgtLang,
    required this.tgtText,
    required this.route,
    required this.audioMs,
    this.totalMs,
    this.cost,
  });

  factory Utterance.fromJson(Map<String, dynamic> j) {
    final times = j['times'] as Map<String, dynamic>?;
    return Utterance(
      id: j['id'] as int?,
      robot: j['robot'] as String,
      at: DateTime.parse(j['at'] as String).toLocal(),
      srcLang: j['srcLang'] as String,
      srcText: j['srcText'] as String,
      tgtLang: j['tgtLang'] as String,
      tgtText: j['tgtText'] as String,
      route: j['route'] as String,
      audioMs: j['audioMs'] as int,
      totalMs: times == null ? null : ['pre', 'stt', 'mt', 'tts'].fold<int>(0, (sum, k) => sum + (times[k] as int)),
      cost: (j['cost'] as num?)?.toDouble(),
    );
  }

  final int? id;
  final String robot;
  final DateTime at;
  final String srcLang;
  final String srcText;
  final String tgtLang;
  final String tgtText;
  final String route;
  final int audioMs;
  final int? totalMs;
  final double? cost;
}

class HistoryPage {
  const HistoryPage(this.items, this.next);

  factory HistoryPage.fromJson(Map<String, dynamic> j) => HistoryPage(
        (j['items'] as List<dynamic>).map((e) => Utterance.fromJson(e as Map<String, dynamic>)).toList(),
        j['next'] as int?,
      );

  final List<Utterance> items;
  final int? next;
}
