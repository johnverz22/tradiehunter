// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import type { AdminTradieDetails } from '../../../services/adminApi';
import { EligibilityCard } from './UserProfileSections';

afterEach(cleanup);

const details = (overrides: Partial<AdminTradieDetails>): AdminTradieDetails => ({
  isAvailable: true,
  online: true,
  lastSeenAtUtc: null,
  hasInsurance: false,
  isGstRegistered: false,
  serviceRadiusKm: 25,
  cancellationCount: 0,
  bankAccountVerified: false,
  credentials: [],
  rates: [],
  schedule: [],
  isOfferable: true,
  offerableServiceCount: 0,
  eligibilityIssues: [],
  eligibilityReasons: [],
  ...overrides,
});

it('shows Active when only some listed services are offerable', () => {
  render(
    <EligibilityCard
      details={details({
        offerableServiceCount: 2,
        rates: [
          { serviceId: 1, serviceName: 'Plumbing', requiresLicence: true, hourlyRate: 85 },
          { serviceId: 2, serviceName: 'Gasfitting', requiresLicence: true, hourlyRate: 85 },
          { serviceId: 5, serviceName: 'Carpentry', requiresLicence: false, hourlyRate: 50 },
        ],
        eligibilityReasons: [
          {
            code: 'no_insurance',
            message: 'Carpentry is hidden until a current insurance certificate is approved.',
            serviceId: 5,
            serviceName: 'Carpentry',
          },
        ],
      })}
    />,
  );

  expect(screen.getByText('Active').className).toContain('badge-ok');
  expect(screen.getByText(/Eligible for 2 of 3 services/)).toBeTruthy();
});

it('shows Active when every listed service is offerable', () => {
  render(
    <EligibilityCard
      details={details({
        offerableServiceCount: 1,
        rates: [{ serviceId: 1, serviceName: 'Plumbing', requiresLicence: true, hourlyRate: 85 }],
      })}
    />,
  );

  expect(screen.getByText('Active')).toBeTruthy();
  expect(screen.getByText(/Eligible to be suggested to homeowners/)).toBeTruthy();
});
