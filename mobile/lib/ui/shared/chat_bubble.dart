// ThChatBubble: one message in the job chat (moved out of chat_screen.dart).
//
// The time and the tail corner belong to the last bubble of a group only. No
// sender name is drawn (the thread is one-to-one and the header names the
// other person), so every bubble carries it in its semantic label instead.
import 'package:flutter/material.dart';
import 'package:flutter/semantics.dart';
import 'package:flutter/services.dart';
import 'package:intl/intl.dart';

import '../../models/marketplace.dart';
import '../design/th_tokens.dart';

/// Share of the chat pane (not the screen) a bubble may fill.
const _maxWidthFactor = 0.8;

const _copyLabel = 'Copy';

class ThChatBubble extends StatelessWidget {
  final ChatMessage message;
  final bool failed;
  final bool isLastInGroup;
  final VoidCallback? onRetry;

  const ThChatBubble({
    super.key,
    required this.message,
    this.failed = false,
    this.isLastInGroup = true,
    this.onRetry,
  });

  Future<void> _copy() =>
      Clipboard.setData(ClipboardData(text: message.text ?? ''));

  Future<void> _showCopyMenu(BuildContext context, Offset position) async {
    final overlay =
        Overlay.of(context).context.findRenderObject()! as RenderBox;
    final local = overlay.globalToLocal(position);
    final action = await showMenu<String>(
      context: context,
      position: RelativeRect.fromRect(
        local & Size.zero,
        Offset.zero & overlay.size,
      ),
      items: const [PopupMenuItem(value: _copyLabel, child: Text(_copyLabel))],
    );
    if (action == _copyLabel) await _copy();
  }

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final m = message;
    final mine = m.sentByMe;
    final text = m.text ?? '';
    final time = DateFormat('h:mm a').format(m.sentAtUtc.toLocal());
    final sender = mine
        ? 'You'
        : (m.senderName.trim().isNotEmpty ? m.senderName.trim() : 'Them');
    const round = Radius.circular(Radii.chatBubble);
    final tail = Radius.circular(
      isLastInGroup ? Radii.chatBubbleTail : Radii.chatBubble,
    );

    return LayoutBuilder(
      builder: (context, constraints) => Align(
        alignment: mine ? Alignment.centerRight : Alignment.centerLeft,
        child: ConstrainedBox(
          constraints: BoxConstraints(
            maxWidth: constraints.maxWidth * _maxWidthFactor,
          ),
          child: Column(
            crossAxisAlignment: mine
                ? CrossAxisAlignment.end
                : CrossAxisAlignment.start,
            spacing: Space.s1,
            children: [
              Semantics(
                container: true,
                label: '$sender, $text, $time',
                excludeSemantics: true,
                onLongPress: _copy,
                customSemanticsActions: {
                  const CustomSemanticsAction(label: _copyLabel): _copy,
                },
                child: GestureDetector(
                  onLongPressStart: (details) =>
                      _showCopyMenu(context, details.globalPosition),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: Space.s4,
                      vertical: Space.s3,
                    ),
                    decoration: BoxDecoration(
                      color: mine ? c.brand : c.surface,
                      border: mine ? null : Border.all(color: c.line),
                      borderRadius: BorderRadius.only(
                        topLeft: round,
                        topRight: round,
                        bottomLeft: mine ? round : tail,
                        bottomRight: mine ? tail : round,
                      ),
                    ),
                    child: Text(
                      text,
                      style: THType.body.copyWith(
                        height: 1.45,
                        color: mine ? c.onBrand : c.text,
                      ),
                    ),
                  ),
                ),
              ),
              // A failed send always says so, wherever it sits in its group.
              if (failed)
                InkWell(
                  onTap: onRetry,
                  borderRadius: BorderRadius.circular(Radii.control),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: Space.s1,
                      vertical: Space.s3,
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: Space.s1,
                      children: [
                        Icon(
                          Icons.error_outline,
                          size: Sizes.iconSm,
                          color: c.danger,
                        ),
                        Flexible(
                          child: Text(
                            'Not sent — tap to retry',
                            style: THType.meta.copyWith(
                              fontWeight: FW.semibold,
                              color: c.danger,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                )
              else if (isLastInGroup)
                Padding(
                  padding: EdgeInsets.only(
                    left: mine ? 0 : Space.s2,
                    right: mine ? Space.s2 : 0,
                  ),
                  // Already part of the bubble's label.
                  child: ExcludeSemantics(
                    child: Text(
                      time,
                      style: THType.meta.copyWith(
                        fontSize: THType.compact.fontSize,
                        color: c.textSoft,
                      ),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}
