import React from 'react';
import { Button } from '../../../components/Button';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import { Modal } from '../../../components/Modal';
import type { AdminService } from '../../../services/adminApi';

interface Props {
  service: AdminService;
  onEdit: () => void;
  onDelete: () => void;
  onClose: () => void;
}

const credentialLabel = (t: string) => (t === 'Other' ? 'Other document' : t);

/** Read-only service summary; Edit and Delete hand off to the page's dialogs. */
export const ServiceDetailModal: React.FC<Props> = ({ service, onEdit, onDelete, onClose }) => (
  <Modal
    open
    onClose={onClose}
    title={service.name}
    footer={
      <>
        <Button kind="secondary" onClick={onEdit}>
          Edit
        </Button>
        <Button kind="danger-outline" onClick={onDelete}>
          Delete
        </Button>
      </>
    }
  >
    <DescriptionList>
      <InfoRow label="Category">
        {service.categoryPath.length > 0 ? service.categoryPath.join(' › ') : service.category}
      </InfoRow>
      <InfoRow label="Licence">
        {service.requiresLicence ? `Required — ${service.licenceBoard}` : 'Not required'}
      </InfoRow>
      <InfoRow label="Insurance">
        {service.requiresInsurance ? 'Required' : 'Not required'}
      </InfoRow>
      <InfoRow label="Credentials">
        {service.requiredCredentialTypes.length > 0
          ? service.requiredCredentialTypes.map(credentialLabel).join(', ')
          : 'None'}
      </InfoRow>
    </DescriptionList>
  </Modal>
);
