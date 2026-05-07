using System.Linq;
using SafeExamBrowser.Core.Contracts.OperationModel;
using SafeExamBrowser.Core.Contracts.OperationModel.Events;
using SafeExamBrowser.I18n.Contracts;
using SafeExamBrowser.Monitoring.Contracts;
using SafeExamBrowser.UserInterface.Contracts.MessageBox;

namespace SafeExamBrowser.Runtime.Operations.Session
{
	internal class PortScanOperation : SessionOperation
	{
		private readonly IPortScanner scanner;

		public override event StatusChangedEventHandler StatusChanged;

		public PortScanOperation(Dependencies dependencies, IPortScanner scanner) : base(dependencies)
		{
			this.scanner = scanner;
		}

		public override OperationResult Perform()
		{
			return ValidatePolicy();
		}

		public override OperationResult Repeat()
		{
			return ValidatePolicy();
		}

		public override OperationResult Revert()
		{
			return OperationResult.Success;
		}

		private OperationResult ValidatePolicy()
		{
			var result = OperationResult.Success;

			Logger.Info("Validating forbidden port policy...");
			StatusChanged?.Invoke(TextKey.OperationStatus_ValidateForbiddenPortPolicy);

			var activePorts = scanner.GetForbiddenActivePorts();

			if (activePorts.Any())
			{
				var portList = string.Join(", ", activePorts);

				result = OperationResult.Aborted;
				Logger.Error($"Detected forbidden TCP ports active on this system: {portList}. Aborting...");
				ShowMessageBox(TextKey.MessageBox_ForbiddenPortDetected, TextKey.MessageBox_ForbiddenPortDetectedTitle, icon: MessageBoxIcon.Error);
			}

			return result;
		}
	}
}
