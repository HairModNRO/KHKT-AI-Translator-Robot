import 'package:flutter/material.dart';

import '../api/languages.dart';
import '../api/models.dart';

class UtteranceTile extends StatelessWidget {
  const UtteranceTile({super.key, required this.item, this.onPlay});

  final Utterance item;
  final VoidCallback? onPlay;

  static String _two(int v) => v.toString().padLeft(2, '0');

  static String stamp(DateTime t) =>
      '${_two(t.day)}/${_two(t.month)} ${_two(t.hour)}:${_two(t.minute)}:${_two(t.second)}';

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final details = [
      '${languageName(item.srcLang)} → ${languageName(item.tgtLang)}',
      stamp(item.at),
      item.route,
      if (item.totalMs != null) '${item.totalMs} ms',
      if (item.cost != null) '\$${item.cost!.toStringAsFixed(5)}',
    ].join(' · ');
    return Card(
      child: ListTile(
        title: Text(item.srcText),
        subtitle: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(item.tgtText, style: TextStyle(color: theme.colorScheme.primary)),
            Text(details, style: theme.textTheme.bodySmall),
          ],
        ),
        trailing: onPlay == null
            ? null
            : IconButton(icon: const Icon(Icons.play_arrow), tooltip: 'Phát', onPressed: onPlay),
        onTap: onPlay,
      ),
    );
  }
}
