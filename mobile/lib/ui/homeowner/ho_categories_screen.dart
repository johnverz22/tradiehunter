import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../models/marketplace.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_state_view.dart';
import '../shared/th_category_browser.dart';

/// Service-catalog category picker composed for the v2 system (needs-design).
class HoCategoriesScreen extends ConsumerStatefulWidget {
  const HoCategoriesScreen({super.key});

  @override
  ConsumerState<HoCategoriesScreen> createState() => _HoCategoriesScreenState();
}

class _HoCategoriesScreenState extends ConsumerState<HoCategoriesScreen> {
  List<ServiceOption>? _catalog;
  bool _loading = true;
  String? _error;
  String _query = '';

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final catalog = await ref
          .read(jobsRepositoryProvider)
          .getServiceCatalog();
      if (!mounted) return;
      setState(() {
        _catalog = catalog;
        _loading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _error = 'Could not load services. Please try again.';
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) => ThScope(
    themeMode: ref.watch(themeModeProvider),
    child: THScaffold(
      appBar: const THAppBar(title: 'Categories'),
      scrollable: false,
      body: _loading && _catalog == null
          ? const ThStateView.loading(label: 'Loading services...')
          : _error != null && _catalog == null
          ? ThStateView.error(message: _error!, onRetry: _load)
          : _buildCatalog(context),
    ),
  );

  Widget _buildCatalog(BuildContext context) {
    final catalog = _catalog ?? const <ServiceOption>[];
    if (catalog.isEmpty) {
      return const ThStateView.empty(
        icon: Icons.handyman_outlined,
        title: 'No services available',
        body: 'Please check back later.',
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (_error != null) ThStateView.error(message: _error!, onRetry: _load),
        THTextField(
          label: 'Find a service',
          hint: 'Search plumbing, electrical, building…',
          icon: Icons.search,
          onChanged: (value) => setState(() => _query = value),
        ),
        const SizedBox(height: Space.s3),
        Expanded(
          child: ThCategoryBrowser<ServiceOption>(
            services: catalog,
            query: _query,
            onSelected: (service) =>
                context.push('/find-tradie', extra: service.id),
          ),
        ),
      ],
    );
  }
}
