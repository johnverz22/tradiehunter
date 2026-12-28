import React, { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { MessageSquare, Image as ImageIcon } from 'lucide-react';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { PageHeader } from '../../../components/PageHeader';
import { StatusBadge } from '../../../components/StatusBadge';
import { Badge } from '../../../components/Badge';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import { JobProgressStepper } from '../../../components/JobProgressStepper';
import { JobOffersCard } from '../components/JobOffersCard';
import { JobPaymentCard } from '../components/JobPaymentCard';
import { useJobDetail } from '../hooks/useJobs';
import { waiveCancellationFee, markCancellationFeePaid } from '../../../services/adminApi';
import { safeHref } from '../../../utils/safeHref';

// ── Formatters ────────────────────────────────────────────────────────────────

const formatJobId = (id: number) => `JOB-${String(id).padStart(5, '0')}`;

const timeFormat = new Intl.DateTimeFormat('en-NZ', {
  hour: 'numeric',
  minute: '2-digit',
});

const dateTimeFormat = new Intl.DateTimeFormat('en-NZ', {
  day: 'numeric',
  month: 'short',
  hour: 'numeric',
  minute: '2-digit',
});

// ── Component ─────────────────────────────────────────────────────────────────

export const JobDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const qc = useQueryClient();
  // useJobDetail polls while the job is active, so the page stays current on its own.
  const { data: job, isLoading } = useJobDetail(Number(id));
  const [waiveReason, setWaiveReason] = useState('');
  const [showWaiveBox, setShowWaiveBox] = useState(false);
  const [feeActionBusy, setFeeActionBusy] = useState(false);
  const [feeActionError, setFeeActionError] = useState<string | null>(null);

  if (isLoading)
    return (
      <p className="muted" role="status" aria-busy="true">
        Loading job…
      </p>
    );
  if (!job)
    return (
      <Banner variant="error" title="Job not found">
        This job does not exist or is no longer available.
      </Banner>
    );

  const history = [...job.statusHistory].sort(
    (a, b) => new Date(a.changedAtUtc).getTime() - new Date(b.changedAtUtc).getTime(),
  );

  return (
    <div className="stack">
      <PageHeader
        title={job.title}
        description={`${formatJobId(job.id)} · ${job.category} · ${job.address ?? 'No address'}`}
        backLink={{ to: '/jobs', label: 'Jobs' }}
        badge={<StatusBadge status={job.status} size="lg" />}
      />

      {/* Status stepper — correct status mapping, live updates, sublabels */}
      <section className="card">
        <div className="card-body">
          <JobProgressStepper
            status={job.status}
            statusHistory={job.statusHistory}
            flowVersion={job.flowVersion}
          />
        </div>
      </section>

      <div className="grid side">
        <div className="stack">
          <section className="card">
            <div className="card-head">
              <h2>Job details</h2>
            </div>
            <div className="card-body">
              {job.description && <p className="desc-text">{job.description}</p>}
              <DescriptionList>
                <InfoRow label="Urgency" valueClassName={job.urgency === 'Urgent' ? 'c-danger' : undefined}>
                  {job.urgency}
                </InfoRow>
                <InfoRow label="Category">{job.category}</InfoRow>
                <InfoRow label="Schedule">{job.scheduleStatus}</InfoRow>
                {job.scheduledDateUtc && (
                  <InfoRow label="Scheduled">{dateTimeFormat.format(new Date(job.scheduledDateUtc))}</InfoRow>
                )}
                <InfoRow label="Posted">{dateTimeFormat.format(new Date(job.createdAtUtc))}</InfoRow>
                <InfoRow label="Last updated">{dateTimeFormat.format(new Date(job.updatedAtUtc))}</InfoRow>
              </DescriptionList>
            </div>
          </section>

          <section className="card">
            <div className="card-head">
              <h2>Photos ({job.photos.length})</h2>
              <ImageIcon size={16} className="c-soft" aria-hidden="true" />
            </div>
            <div className="card-body">
              {job.photos.length === 0 ? (
                <p className="muted">No photos attached.</p>
              ) : (
                <div className="photo-grid">
                  {job.photos.map((photo) => (
                    <a
                      key={photo.id}
                      href={safeHref(photo.url)}
                      target="_blank"
                      rel="noopener noreferrer"
                      className="photo-tile"
                    >
                      <img src={photo.url} alt={photo.originalFileName ?? `Photo ${photo.id}`} loading="lazy" />
                    </a>
                  ))}
                </div>
              )}
            </div>
          </section>

          {job.offers && <JobOffersCard offers={job.offers} />}

          <section className="card">
            <div className="card-head">
              <h2>Chat transcript ({job.chatTranscript.length})</h2>
              <MessageSquare size={16} className="c-soft" aria-hidden="true" />
            </div>
            <div className="card-body">
              {job.chatTranscript.length === 0 ? (
                <p className="muted">No messages yet.</p>
              ) : (
                <ol className="timeline chat-scroll" tabIndex={0} aria-label="Chat transcript">
                  {job.chatTranscript.map((msg) => (
                    <li key={msg.id}>
                      <span className="t-meta">{msg.senderName}</span>
                      <div>
                        <div className="ev">{msg.content}</div>
                        <div className="meta">
                          <time dateTime={msg.sentAtUtc}>{dateTimeFormat.format(new Date(msg.sentAtUtc))}</time>
                        </div>
                      </div>
                    </li>
                  ))}
                </ol>
              )}
            </div>
          </section>
        </div>

        <div className="stack">
          <section className="card">
            <div className="card-head">
              <h2>Homeowner</h2>
            </div>
            <div className="card-body">
              <DescriptionList>
                <InfoRow label="Name">
                  <Link to={`/users/${job.homeownerId}`} className="cell-link">
                    {job.homeownerName}
                  </Link>
                </InfoRow>
                <InfoRow label="User ID" valueClassName="mono">
                  {job.homeownerId}
                </InfoRow>
              </DescriptionList>
            </div>
          </section>

          {job.matchedTradieId && (
            <section className="card">
              <div className="card-head">
                <h2>Tradie</h2>
              </div>
              <div className="card-body">
                <DescriptionList>
                  <InfoRow label="Name">
                    <Link to={`/users/${job.matchedTradieId}`} className="cell-link">
                      {job.tradeName ?? job.matchedTradieId}
                    </Link>
                  </InfoRow>
                  <InfoRow label="Status">{job.status}</InfoRow>
                </DescriptionList>
              </div>
            </section>
          )}

          <JobPaymentCard job={job} />

          {job.cancellationFee && (
            <section className="card">
              <div className="card-head">
                <h2>Cancellation fee</h2>
                <Badge
                  tone={
                    job.cancellationFee.status === 'Paid'
                      ? 'ok'
                      : job.cancellationFee.status === 'Waived'
                        ? 'neutral'
                        : 'warn'
                  }
                >
                  {job.cancellationFee.status}
                </Badge>
              </div>
              <div className="card-body stack">
                {feeActionError && <Banner variant="error">{feeActionError}</Banner>}
                <DescriptionList>
                  <InfoRow label="Total fee">${job.cancellationFee.fee.toFixed(2)}</InfoRow>
                  <InfoRow label="Tradie share">${job.cancellationFee.tradieShare.toFixed(2)}</InfoRow>
                  <InfoRow label="Platform share">${job.cancellationFee.platformShare.toFixed(2)}</InfoRow>
                  {job.cancellationFee.dueAtUtc && (
                    <InfoRow label="Due by">{dateTimeFormat.format(new Date(job.cancellationFee.dueAtUtc))}</InfoRow>
                  )}
                  {job.cancellationFee.waivedReason && (
                    <InfoRow label="Waived reason">{job.cancellationFee.waivedReason}</InfoRow>
                  )}
                  {job.cancellationFee.breakdown.map((b, i) => (
                    <InfoRow key={i} label={b.label}>
                      ${b.amount.toFixed(2)}
                    </InfoRow>
                  ))}
                </DescriptionList>

                {job.cancellationFee.status === 'Pending' && (
                  <div className="stack">
                    <div className="row" style={{ gap: 'var(--sp-2)' }}>
                      <Button
                        kind="accent"
                        disabled={feeActionBusy}
                        onClick={async () => {
                          setFeeActionError(null);
                          setFeeActionBusy(true);
                          try {
                            await markCancellationFeePaid(job.cancellationFee!.id);
                            await qc.invalidateQueries({ queryKey: ['admin', 'jobs', job.id] });
                          } catch {
                            setFeeActionError('Could not mark fee as paid.');
                          } finally {
                            setFeeActionBusy(false);
                          }
                        }}
                      >
                        Mark paid
                      </Button>
                      <Button
                        kind="ghost"
                        disabled={feeActionBusy}
                        onClick={() => setShowWaiveBox((v) => !v)}
                      >
                        Waive fee
                      </Button>
                    </div>
                    {showWaiveBox && (
                      <div className="stack">
                        <input
                          className="field"
                          placeholder="Required reason for waiving fee…"
                          value={waiveReason}
                          onChange={(e) => setWaiveReason(e.target.value)}
                        />
                        <Button
                          kind="danger"
                          disabled={feeActionBusy || !waiveReason.trim()}
                          onClick={async () => {
                            setFeeActionError(null);
                            setFeeActionBusy(true);
                            try {
                              await waiveCancellationFee(job.cancellationFee!.id, waiveReason.trim());
                              setShowWaiveBox(false);
                              setWaiveReason('');
                              await qc.invalidateQueries({ queryKey: ['admin', 'jobs', job.id] });
                            } catch {
                              setFeeActionError('Could not waive fee.');
                            } finally {
                              setFeeActionBusy(false);
                            }
                          }}
                        >
                          Confirm waive
                        </Button>
                      </div>
                    )}
                  </div>
                )}
              </div>
            </section>
          )}

          <section className="card">
            <div className="card-head">
              <h2>Activity timeline</h2>
            </div>
            <div className="card-body">
              <ol className="timeline">
                <li className="done">
                  <time dateTime={job.createdAtUtc}>{timeFormat.format(new Date(job.createdAtUtc))}</time>
                  <div>
                    <div className="ev">Job posted by {job.homeownerName}</div>
                    <div className="meta">{dateTimeFormat.format(new Date(job.createdAtUtc))}</div>
                  </div>
                </li>
                {history.map((h) => (
                  <li key={h.id} className="done">
                    <time dateTime={h.changedAtUtc}>{timeFormat.format(new Date(h.changedAtUtc))}</time>
                    <div>
                      <div className="ev">
                        Status changed to <strong>{h.toStatus}</strong>
                      </div>
                      <div className="meta">
                        {h.changedByName ?? h.changedByUserId} · {dateTimeFormat.format(new Date(h.changedAtUtc))}
                        {h.reason ? ` · ${h.reason}` : ''}
                      </div>
                    </div>
                  </li>
                ))}
              </ol>
              {history.length === 0 && <p className="muted">No status changes recorded yet.</p>}
            </div>
          </section>
        </div>
      </div>
    </div>
  );
};
