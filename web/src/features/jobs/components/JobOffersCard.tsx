import React from 'react';
import { Link } from 'react-router-dom';
import { Badge, type BadgeTone } from '../../../components/Badge';
import type { AdminJobOffer } from '../../../services/adminApi';
import { FACTOR_ROWS, boostLabel, factorPercent, reasonLabel, scorePercent } from '../lib/matchFactors';

const dateTimeFormat = new Intl.DateTimeFormat('en-NZ', {
  day: 'numeric',
  month: 'short',
  hour: 'numeric',
  minute: '2-digit',
});

const responseTone = (response: string): BadgeTone => {
  switch (response) {
    case 'Accepted':
      return 'ok';
    case 'Pending':
      return 'info';
    case 'Declined':
    case 'TimedOut':
      return 'warn';
    default:
      return 'neutral';
  }
};

const OfferRow: React.FC<{ offer: AdminJobOffer }> = ({ offer }) => {
  const match = offer.match;
  const boost = match ? boostLabel(match.factors.newTradieBoost) : null;

  return (
    <li className="stack" style={{ gap: 'var(--sp-2)' }}>
      <div className="row" style={{ gap: 'var(--sp-2)', flexWrap: 'wrap', alignItems: 'center' }}>
        <Link to={`/users/${offer.tradieId}`} className="cell-link">
          {offer.tradieName}
        </Link>
        <Badge tone={responseTone(offer.response)}>{offer.response}</Badge>
        <Badge>{offer.stage}</Badge>
        {match && <strong>{scorePercent(match.score)}</strong>}
      </div>
      <div className="meta">
        Offered {dateTimeFormat.format(new Date(offer.offeredAtUtc))}
        {offer.respondedAtUtc ? ` · answered ${dateTimeFormat.format(new Date(offer.respondedAtUtc))}` : ''}
      </div>

      {match ? (
        <details>
          <summary>Why this tradie (rule v{match.version})</summary>
          <div className="stack" style={{ marginTop: 'var(--sp-2)' }}>
            {match.reasonCodes.length > 0 && (
              <div className="row" style={{ gap: 'var(--sp-1)', flexWrap: 'wrap' }}>
                {match.reasonCodes.map((code) => (
                  <Badge key={code} tone="ok">
                    {reasonLabel(code)}
                  </Badge>
                ))}
              </div>
            )}
            <div className="table-wrap">
              <table className="table">
                <thead>
                  <tr>
                    <th scope="col">Factor</th>
                    <th scope="col">Value</th>
                    <th scope="col">Weight</th>
                  </tr>
                </thead>
                <tbody>
                  {FACTOR_ROWS.map((row) => (
                    <tr key={row.key}>
                      <th scope="row">{row.label}</th>
                      <td>{factorPercent(match.factors[row.key])}</td>
                      <td>{row.weightPct}%</td>
                    </tr>
                  ))}
                  {boost && (
                    <tr>
                      <th scope="row">New-tradie boost</th>
                      <td>{boost}</td>
                      <td>on top</td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
            <div className="meta">
              {match.distanceKm.toFixed(1)} km away
              {match.rating > 0 ? ` · rated ${match.rating.toFixed(1)}` : ' · no rating yet'}. Saved when the offer
              was made; later changes to ratings or weights do not alter it.
            </div>
          </div>
        </details>
      ) : (
        <div className="meta">No match details were saved for this offer.</div>
      )}
    </li>
  );
};

/** Staff view of every offer on a job, with the factor values saved when each was made (13b R2). */
export const JobOffersCard: React.FC<{ offers: AdminJobOffer[] }> = ({ offers }) => (
  <section className="card">
    <div className="card-head">
      <h2>Offers ({offers.length})</h2>
    </div>
    <div className="card-body">
      {offers.length === 0 ? (
        <p className="muted">No offers have been made on this job.</p>
      ) : (
        <ol className="stack" style={{ listStyle: 'none', padding: 0, margin: 0 }}>
          {offers.map((offer) => (
            <OfferRow key={offer.id} offer={offer} />
          ))}
        </ol>
      )}
    </div>
  </section>
);
