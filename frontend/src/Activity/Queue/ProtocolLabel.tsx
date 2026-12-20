import React from 'react';
import Label, { LabelProps } from 'Components/Label';
import DownloadProtocol from 'DownloadClient/DownloadProtocol';
import styles from './ProtocolLabel.module.css';

interface ProtocolLabelProps
  extends Omit<LabelProps, 'children' | 'className'> {
  protocol: DownloadProtocol;
}

const PROTOCOL_NAMES: Record<DownloadProtocol, string> = {
  usenet: 'nzb',
  torrent: 'torrent',
  directDownload: 'ddl',
  unknown: 'unknown',
};

function ProtocolLabel({ protocol, ...otherProps }: ProtocolLabelProps) {
  const protocolName = PROTOCOL_NAMES[protocol];

  return (
    <Label className={styles[protocol]} {...otherProps}>
      <span className={styles.text}>{protocolName}</span>
    </Label>
  );
}

export default ProtocolLabel;
