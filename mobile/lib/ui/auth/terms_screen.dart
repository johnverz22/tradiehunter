// Terms and Conditions, bundled in the app so it opens before sign-in.
// DRAFT: needs review by a New Zealand lawyer before release (docs/PRD.md).
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';

const _updated = 'Last updated: 27 December 2026';

const _sections = <(String, String)>[
  (
    '1. About these terms',
    'These terms apply when you use TradieHunter. By creating an account or '
        'signing in, you agree to them. If you do not agree, do not use the app.',
  ),
  (
    '2. What TradieHunter does',
    'TradieHunter connects homeowners with tradies in New Zealand. The work is '
        'agreed between the homeowner and the tradie. TradieHunter does not carry '
        'out the work and does not employ tradies.',
  ),
  (
    '3. Your account',
    'You must be at least 18. Give accurate information, keep your sign-in '
        'details private and tell us if someone else uses your account.',
  ),
  (
    '4. Tradie responsibilities',
    'You must hold every licence, qualification and insurance your work needs, '
        'keep your details current, do the work with reasonable care and skill, '
        'and meet your own tax obligations.',
  ),
  (
    '5. Checking a tradie',
    'Licences, insurance and other details may be declared by the tradie and '
        'not checked by us. Badges and reviews are not a guarantee. Check that a '
        'tradie is suitable and licensed before work starts.',
  ),
  (
    '6. Bookings, prices and extra costs',
    'Review the rate or quote before you request or accept a job. The final '
        'amount can include hours worked and extra costs the homeowner approves. '
        'Completed work may be approved automatically after the review period '
        'shown in the app.',
  ),
  (
    '7. Payments and fees',
    'Pay using the method shown for your job and upload only genuine receipts. '
        'Commission or platform fees may apply to tradies, homeowners or both, as '
        'shown in the app.',
  ),
  (
    '8. Cancellations and disputes',
    'A cancellation may incur a fee or affect your account. Any fee is shown in '
        'the app. You can raise a dispute in the app with supporting evidence. This '
        'does not stop you using the Disputes Tribunal or other legal options.',
  ),
  (
    '9. Acceptable use',
    'Do not harass others, post false or unlawful content, write fake reviews, '
        'misuse other users’ details or interfere with the app. We may remove '
        'content, or restrict or close accounts that break these terms.',
  ),
  (
    '10. Your information',
    'We use your information to run the service, including matching, chat, '
        'payments and safety. Some of it is shared with the other party to a job, '
        'such as the job address once a booking is accepted. You can ask to see '
        'or correct your information under the Privacy Act 2020.',
  ),
  (
    '11. Our responsibility',
    'Nothing in these terms limits your rights under the Consumer Guarantees '
        'Act 1993, the Fair Trading Act 1986 or any other law that cannot be '
        'excluded. Otherwise, to the extent the law allows, we are not liable for '
        'a tradie’s work, a user’s conduct, or indirect loss.',
  ),
  (
    '12. Changes and governing law',
    'We may update these terms and will tell you about important changes in the '
        'app. New Zealand law applies.',
  ),
];

class ThTermsScreen extends ConsumerWidget {
  const ThTermsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => ThScope(
    themeMode: ref.watch(themeModeProvider),
    child: Builder(
      builder: (context) {
        final c = context.th;
        return Scaffold(
          key: const Key('terms_screen'),
          backgroundColor: c.paper,
          appBar: const THAppBar(title: 'Terms and Conditions'),
          body: SafeArea(
            top: false,
            child: ListView(
              padding: const EdgeInsets.all(Sizes.gutter),
              children: [
                Text(
                  _updated,
                  style: THType.meta.copyWith(color: c.textSoft),
                ),
                for (final (heading, body) in _sections) ...[
                  const SizedBox(height: Space.s5),
                  Semantics(
                    header: true,
                    child: Text(
                      heading,
                      style: THType.title.copyWith(color: c.text),
                    ),
                  ),
                  const SizedBox(height: Space.s2),
                  Text(body, style: THType.body.copyWith(color: c.textSoft)),
                ],
              ],
            ),
          ),
        );
      },
    ),
  );
}
